namespace Api.LLM.Fallback;

/// <summary>流式降级判定结果（规则 id + 是否降级 + 触发原因）。</summary>
internal readonly record struct FallbackDecision(bool ShouldFallback, string? RuleId, FallbackCause? Cause);

/// <summary>单条具名降级判定规则。</summary>
internal interface IFallbackTrigger {
    /// <summary>规则稳定 id（与 YAML trigger_chain 一致）。</summary>
    string RuleId { get; }

    /// <summary>尝试匹配当前异常；命中返回 true 并输出终局决策。</summary>
    bool TryEvaluate(Exception ex, CancellationToken originalToken, out FallbackDecision decision);
}

/// <summary>
/// 流式降级触发规则链 — 按 <c>streaming_fallback.yml</c> 顺序求值，首条命中（包括显式不降级）短路。
/// </summary>
internal sealed class FallbackTriggerChain {
    private readonly IReadOnlyList<IFallbackTrigger> _triggers;

    /// <summary>按配置顺序与状态码集合构建规则链。</summary>
    internal FallbackTriggerChain(IReadOnlyList<string> order, IReadOnlySet<int> statusCodes) {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(statusCodes);
        _triggers = order.Select(id => Create(id, statusCodes)).ToArray();
    }

    /// <summary>顺序求值，首条命中短路；无命中返回不降级。</summary>
    internal FallbackDecision Evaluate(Exception ex, CancellationToken originalToken) {
        foreach (var trigger in _triggers) {
            if (trigger.TryEvaluate(ex, originalToken, out var decision)) {
                return decision;
            }
        }
        return new FallbackDecision(false, null, null);
    }

    private static IFallbackTrigger Create(string ruleId, IReadOnlySet<int> statusCodes) => ruleId switch {
        "user-cancelled" => new UserCancelledTrigger(),
        "connection-error" => new ConnectionErrorTrigger(),
        "http-status" => new HttpStatusTrigger(statusCodes),
        "timeout" => new TimeoutTrigger(),
        "io-error" => new IoErrorTrigger(),
        _ => throw new InvalidOperationException($"[FALLBACK-CHAIN] 未知触发规则 '{ruleId}'"),
    };

    /// <summary>用户主动取消（或令牌已取消）视为终局不降级。</summary>
    private sealed class UserCancelledTrigger : IFallbackTrigger {
        /// <inheritdoc />
        public string RuleId => "user-cancelled";

        /// <inheritdoc />
        public bool TryEvaluate(Exception ex, CancellationToken originalToken, out FallbackDecision decision) {
            var cancelled = originalToken.IsCancellationRequested
                || (ex is OperationCanceledException oce && originalToken.CanBeCanceled && oce.CancellationToken == originalToken);
            decision = cancelled ? new FallbackDecision(false, RuleId, null) : default;
            return cancelled;
        }
    }

    /// <summary>连接级错误（无 HTTP 状态码）不降级，避免翻倍等待。</summary>
    private sealed class ConnectionErrorTrigger : IFallbackTrigger {
        /// <inheritdoc />
        public string RuleId => "connection-error";

        /// <inheritdoc />
        public bool TryEvaluate(Exception ex, CancellationToken originalToken, out FallbackDecision decision) {
            var matched = ex is HttpRequestException { StatusCode: null };
            decision = matched ? new FallbackDecision(false, RuleId, null) : default;
            return matched;
        }
    }

    /// <summary>HTTP 状态码命中配置集合即降级。</summary>
    private sealed class HttpStatusTrigger : IFallbackTrigger {
        private readonly IReadOnlySet<int> _statusCodes;

        /// <summary>使用当前生效的状态码集合创建规则。</summary>
        public HttpStatusTrigger(IReadOnlySet<int> statusCodes) => _statusCodes = statusCodes;

        /// <inheritdoc />
        public string RuleId => "http-status";

        /// <inheritdoc />
        public bool TryEvaluate(Exception ex, CancellationToken originalToken, out FallbackDecision decision) {
            var statusCode = ex switch {
                HttpRequestException { StatusCode: { } code } => (int)code,
                JoinCode.Abstractions.Exceptions.ApiException { StatusCode: { } code } => code,
                _ => (int?)null,
            };
            if (statusCode is null || !_statusCodes.Contains(statusCode.Value)) {
                decision = default;
                return false;
            }
            var cause = statusCode.Value switch {
                529 => FallbackCause.Overloaded529,
                404 => FallbackCause.NotFound404,
                _ => FallbackCause.Other,
            };
            decision = new FallbackDecision(true, RuleId, cause);
            return true;
        }
    }

    /// <summary>超时异常降级。</summary>
    private sealed class TimeoutTrigger : IFallbackTrigger {
        /// <inheritdoc />
        public string RuleId => "timeout";

        /// <inheritdoc />
        public bool TryEvaluate(Exception ex, CancellationToken originalToken, out FallbackDecision decision) {
            var matched = ex is TimeoutException;
            decision = matched ? new FallbackDecision(true, RuleId, FallbackCause.Other) : default;
            return matched;
        }
    }

    /// <summary>IO 异常降级。</summary>
    private sealed class IoErrorTrigger : IFallbackTrigger {
        /// <inheritdoc />
        public string RuleId => "io-error";

        /// <inheritdoc />
        public bool TryEvaluate(Exception ex, CancellationToken originalToken, out FallbackDecision decision) {
            var matched = ex is IOException;
            decision = matched ? new FallbackDecision(true, RuleId, FallbackCause.Other) : default;
            return matched;
        }
    }
}