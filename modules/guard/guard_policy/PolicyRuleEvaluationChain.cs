namespace Core.Policy;

/// <summary>
/// 单类远端策略规则评估器零件 — 一种 <see cref="PolicyType"/> 对应一个具名评估器。
/// </summary>
internal interface IPolicyRuleEvaluator {
    /// <summary>评估器稳定标识（用于诊断/轨迹）。</summary>
    string Id { get; }

    /// <summary>负责的策略类型。</summary>
    PolicyType Type { get; }

    /// <summary>校验规则必填配置；返回 null 表示合法，否则返回错误原因。</summary>
    string? Validate(PolicyRule rule);

    /// <summary>在配置已校验且条件已匹配后执行评估。</summary>
    PolicyEvaluationResult Evaluate(PolicyRule rule, string action, RemotePolicyService service);
}

/// <summary>
/// 远端策略评估链 — 按显式分派表选择评估器，未知类型/动作/缺必填配置一律 fail-closed，
/// 并把「已拒绝但 Action 不是 Deny/Throttle」的结果归一为拒绝（ADR 0196）。
/// </summary>
internal sealed class PolicyRuleEvaluationChain {
    private readonly RemotePolicyService _service;
    private readonly IPolicyRuleEvaluator[] _ordered;
    private readonly FrozenDictionary<PolicyType, IPolicyRuleEvaluator> _byType;

    internal PolicyRuleEvaluationChain(RemotePolicyService service) {
        _service = service;
        _ordered = [
            new ToolUsageLimitEvaluator(),
            new CostLimitEvaluator(),
            new RateLimitEvaluator(),
            new ToolRestrictionEvaluator(),
            new TimeRestrictionEvaluator(),
        ];
        _byType = _ordered.ToFrozenDictionary(static e => e.Type);
        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteLine($"[ORDER] policy-rule-evaluators: {string.Join(" > ", _ordered.Select(static e => e.Id))}");
    }

    internal IReadOnlyList<IPolicyRuleEvaluator> Evaluators => _ordered;

    internal PolicyEvaluationResult Evaluate(PolicyRule rule, string action, Dictionary<string, string>? context) {
        if (!Enum.IsDefined(rule.Type) || !_byType.TryGetValue(rule.Type, out var evaluator)) {
            return FailClosed(rule.RuleId, "unknown-policy-type", $"未知策略类型: {(int)rule.Type}");
        }

        if (!Enum.IsDefined(rule.Action)) {
            return FailClosed(rule.RuleId, "unknown-policy-action", $"未知策略动作: {(int)rule.Action}");
        }

        if (!RemotePolicyService.MatchesConditions(rule, context)) {
            return new PolicyEvaluationResult {
                RuleId = rule.RuleId,
                Allowed = true,
                Action = PolicyAction.Allow,
                Reason = "条件不匹配",
                Metadata = new Dictionary<string, string> {
                    ["evaluator"] = evaluator.Id,
                    ["reason_code"] = "conditions-not-matched"
                }
            };
        }

        if (evaluator.Validate(rule) is { } invalidReason) {
            return FailClosed(rule.RuleId, "invalid-policy-rule", $"策略配置非法({evaluator.Id}): {invalidReason}");
        }

        var result = evaluator.Evaluate(rule, action, _service);
        return Normalize(rule, evaluator.Id, result);
    }

    private static PolicyEvaluationResult Normalize(PolicyRule rule, string evaluatorId, PolicyEvaluationResult result) {
        var metadata = result.Metadata.Count == 0
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(result.Metadata);
        metadata["evaluator"] = evaluatorId;

        if (!result.Allowed) {
            var action = result.Action;
            if (action is not (PolicyAction.Deny or PolicyAction.Throttle)) {
                action = PolicyAction.Deny;
                metadata["policy_action_normalized"] = "true";
                metadata.TryAdd("reason_code", "blocked-action-normalized");
            } else {
                metadata.TryAdd("reason_code", action == PolicyAction.Throttle ? "policy-throttled" : "policy-denied");
            }

            var retryAfter = result.RetryAfter;
            if (action == PolicyAction.Throttle) {
                retryAfter ??= rule.Window ?? FeatureFlagCatalog.GetTimeSpan("RemotePolicy.DefaultThrottleRetryAfterMs");
            }

            return new PolicyEvaluationResult {
                RuleId = result.RuleId,
                Allowed = false,
                Action = action,
                Reason = result.Reason,
                Metadata = metadata,
                RemainingLimit = result.RemainingLimit,
                RetryAfter = retryAfter
            };
        }

        if (result.Action != PolicyAction.Allow && result.Action != PolicyAction.Warn) {
            metadata["policy_action_normalized"] = "true";
        }

        return new PolicyEvaluationResult {
            RuleId = result.RuleId,
            Allowed = true,
            Action = result.Action is PolicyAction.Allow or PolicyAction.Warn ? result.Action : PolicyAction.Allow,
            Reason = result.Reason,
            Metadata = metadata,
            RemainingLimit = result.RemainingLimit,
            RetryAfter = result.RetryAfter
        };
    }

    private static PolicyEvaluationResult FailClosed(string ruleId, string reasonCode, string reason) => new() {
        RuleId = ruleId,
        Allowed = false,
        Action = PolicyAction.Deny,
        Reason = reason,
        Metadata = new Dictionary<string, string> {
            ["reason_code"] = reasonCode
        }
    };

    private static bool HasValidToolList(PolicyRule rule) =>
        rule.RestrictedTools is { Count: > 0 } &&
        rule.RestrictedTools.All(static t => !string.IsNullOrWhiteSpace(t));

    internal static bool TryParseAllowedHours(string? raw, out HashSet<int> allowedHours) {
        allowedHours = [];
        if (string.IsNullOrWhiteSpace(raw)) return false;

        foreach (var part in raw.Split(',')) {
            if (!int.TryParse(part.Trim(), out var hour) || hour is < 0 or > 23) {
                return false;
            }
            allowedHours.Add(hour);
        }

        return allowedHours.Count > 0;
    }

    private sealed class ToolUsageLimitEvaluator : IPolicyRuleEvaluator {
        /// <inheritdoc/>
        public string Id => "tool-usage-limit";
        /// <inheritdoc/>
        public PolicyType Type => PolicyType.ToolUsageLimit;
        /// <inheritdoc/>
        public string? Validate(PolicyRule rule) => rule.Limit is >= 0 ? null : "Limit 必填且不能为负数";
        /// <inheritdoc/>
        public PolicyEvaluationResult Evaluate(PolicyRule rule, string action, RemotePolicyService service) =>
            service.EvaluateUsageLimit(rule, action);
    }

    private sealed class CostLimitEvaluator : IPolicyRuleEvaluator {
        /// <inheritdoc/>
        public string Id => "cost-limit";
        /// <inheritdoc/>
        public PolicyType Type => PolicyType.CostLimit;
        /// <inheritdoc/>
        public string? Validate(PolicyRule rule) => rule.CostLimit is >= 0 ? null : "CostLimit 必填且不能为负数";
        /// <inheritdoc/>
        public PolicyEvaluationResult Evaluate(PolicyRule rule, string action, RemotePolicyService service) =>
            service.EvaluateCostLimit(rule);
    }

    private sealed class RateLimitEvaluator : IPolicyRuleEvaluator {
        /// <inheritdoc/>
        public string Id => "rate-limit";
        /// <inheritdoc/>
        public PolicyType Type => PolicyType.RateLimit;
        /// <inheritdoc/>
        public string? Validate(PolicyRule rule) =>
            rule.Window is { } window && window > TimeSpan.Zero && rule.Limit is >= 0
                ? null
                : "Window 必须大于 0 且 Limit 必填且不能为负数";
        /// <inheritdoc/>
        public PolicyEvaluationResult Evaluate(PolicyRule rule, string action, RemotePolicyService service) =>
            service.EvaluateRateLimit(rule, action);
    }

    private sealed class ToolRestrictionEvaluator : IPolicyRuleEvaluator {
        /// <inheritdoc/>
        public string Id => "tool-restriction";
        /// <inheritdoc/>
        public PolicyType Type => PolicyType.ToolRestriction;
        /// <inheritdoc/>
        public string? Validate(PolicyRule rule) => HasValidToolList(rule) ? null : "RestrictedTools 必填且不能含空项";
        /// <inheritdoc/>
        public PolicyEvaluationResult Evaluate(PolicyRule rule, string action, RemotePolicyService service) =>
            service.EvaluateToolRestriction(rule, action);
    }

    private sealed class TimeRestrictionEvaluator : IPolicyRuleEvaluator {
        /// <inheritdoc/>
        public string Id => "time-restriction";
        /// <inheritdoc/>
        public PolicyType Type => PolicyType.TimeRestriction;
        /// <inheritdoc/>
        public string? Validate(PolicyRule rule) =>
            rule.Conditions != null &&
            rule.Conditions.TryGetValue("allowedHours", out var raw) &&
            PolicyRuleEvaluationChain.TryParseAllowedHours(raw, out _)
                ? null
                : "Conditions.allowedHours 必填且必须为 0-23 的逗号分隔小时列表";
        /// <inheritdoc/>
        public PolicyEvaluationResult Evaluate(PolicyRule rule, string action, RemotePolicyService service) =>
            service.EvaluateTimeRestriction(rule);
    }
}