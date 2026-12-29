namespace Core.Context.Compact;

/// <summary>模型压缩提案中的策略建议（DSG085）— 仅作建议，不能越权修改用户配置。</summary>
public enum CompactionStrategyHint {
    /// <summary>跟随当前生效策略。</summary>
    Auto,
    /// <summary>建议 claude-code 策略。</summary>
    ClaudeCode,
    /// <summary>建议 map-reduce 策略。</summary>
    MapReduce,
    /// <summary>建议 handoff 策略。</summary>
    Handoff
}

/// <summary>结构化压缩提案（DSG085）— AI/用户通过 /compact JSON 参数提交语义建议。</summary>
public sealed record CompactionProposal {
    /// <summary>空提案。</summary>
    public static CompactionProposal Empty { get; } = new();

    /// <summary>压缩目标（进入摘要指令）。</summary>
    public string Goal { get; init; } = string.Empty;
    /// <summary>需要重点关注的内容。</summary>
    public IReadOnlyList<string> Focus { get; init; } = [];
    /// <summary>需要机械保留的内容锚点（请求级微压缩会恢复包含锚点的旧工具结果）。</summary>
    public IReadOnlyList<string> Preserve { get; init; } = [];
    /// <summary>策略建议；实际策略由机械策略边界裁定。</summary>
    public CompactionStrategyHint StrategyHint { get; init; } = CompactionStrategyHint.Auto;
    /// <summary>期望压缩到的 token 数（仅供摘要提示，不绕过管线预算校验）。</summary>
    public int? TargetTokens { get; init; }

    /// <summary>是否没有任何提案内容。</summary>
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Goal) && Focus.Count == 0 && Preserve.Count == 0
        && StrategyHint == CompactionStrategyHint.Auto && TargetTokens is null;
}

/// <summary>/compact 参数解析结果（DSG085）。</summary>
public sealed class CompactionInstructionParseResult {
    /// <summary>是否为结构化 JSON 提案。</summary>
    public bool IsStructured { get; init; }
    /// <summary>解析出的提案；非结构化文本时 Goal 为原文。</summary>
    public CompactionProposal Proposal { get; init; } = CompactionProposal.Empty;
    /// <summary>传给摘要生成的自定义指令文本。</summary>
    public string CustomInstructions { get; init; } = string.Empty;
    /// <summary>结构化提案校验错误；非 null 时调用方应拒绝本次压缩。</summary>
    public string? Error { get; init; }
}

/// <summary>DSG085 /compact 提案解析器 — JSON 对象视为结构化提案，其余文本保持既有摘要指令行为。</summary>
public static class CompactionProposalParser {
    /// <summary>单字段最多条数（Focus / Preserve）。</summary>
    public const int MaxItemsPerField = 32;
    /// <summary>单个条目最大字符数。</summary>
    public const int MaxItemLength = 512;
    /// <summary>目标 token 下限。</summary>
    public const int MinTargetTokens = 256;
    /// <summary>目标 token 上限。</summary>
    public const int MaxTargetTokens = 10_000_000;

    /// <summary>解析 /compact 原始参数。</summary>
    /// <param name="rawInstruction">原始参数字符串。</param>
    /// <returns>解析结果；结构化字段非法时 Error 非 null。</returns>
    public static CompactionInstructionParseResult Parse(string? rawInstruction) {
        var raw = (rawInstruction ?? string.Empty).Trim();
        if (raw.Length == 0) return new CompactionInstructionParseResult();
        for (var depth = 0; depth < 3; depth++) {
            if (!raw.StartsWith('{')) return Plain(raw);
            var unwrapped = TryUnwrapEnvelopeText(raw);
            if (unwrapped is null) break;
            raw = unwrapped.Trim();
            if (raw.Length == 0) return new CompactionInstructionParseResult();
        }
        return ParseJsonCandidate(raw);
    }

    private static CompactionInstructionParseResult Plain(string raw) => new() {
        Proposal = new CompactionProposal { Goal = raw },
        CustomInstructions = raw,
    };

    private static CompactionInstructionParseResult ParseJsonCandidate(string raw) {
        if (!raw.StartsWith('{')) return Plain(raw);
        JsonDocument document;
        try {
            document = JsonDocument.Parse(raw);
        } catch (JsonException) {
            // 看起来像 JSON 但语法不完整时按既有纯文本摘要指令处理，不破坏用户输入。
            return Plain(raw);
        }
        using (document) {
            if (document.RootElement.ValueKind != JsonValueKind.Object) return Invalid("结构化提案必须是 JSON 对象");
            var error = ReadProposal(document.RootElement, out var proposal);
            if (error is not null) return Invalid(error);
            return new CompactionInstructionParseResult {
                IsStructured = true,
                Proposal = proposal,
                CustomInstructions = BuildCustomInstructions(proposal),
            };
        }
    }

    private static string? TryUnwrapEnvelopeText(string raw) {
        try {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1
                || !root.TryGetProperty("instructions", out var value) || value.ValueKind != JsonValueKind.String)
                return null;
            var inner = value.GetString();
            return string.IsNullOrWhiteSpace(inner) ? null : inner;
        } catch (JsonException) {
            return null;
        }
    }

    private static string? ReadProposal(JsonElement root, out CompactionProposal proposal) {
        var goal = string.Empty;
        var focus = new List<string>();
        var preserve = new List<string>();
        var hint = CompactionStrategyHint.Auto;
        int? targetTokens = null;
        foreach (var property in root.EnumerateObject()) {
            string? error;
            switch (property.Name) {
                case "goal":
                    error = ReadGoal(property.Value, out goal);
                    break;
                case "focus":
                    error = ReadStringList("focus", property.Value, focus);
                    break;
                case "preserve":
                    error = ReadStringList("preserve", property.Value, preserve);
                    break;
                case "strategy":
                    error = ReadHint(property.Value, out hint);
                    break;
                case "targetTokens":
                    error = ReadTargetTokens(property.Value, out targetTokens);
                    break;
                default:
                    error = null;
                    break;
            }
            if (error is not null) {
                proposal = CompactionProposal.Empty;
                return error;
            }
        }
        proposal = new CompactionProposal {
            Goal = goal,
            Focus = focus.Distinct(StringComparer.Ordinal).ToList(),
            Preserve = preserve.Distinct(StringComparer.Ordinal).ToList(),
            StrategyHint = hint,
            TargetTokens = targetTokens,
        };
        return null;
    }

    private static string? ReadGoal(JsonElement value, out string goal) {
        if (value.ValueKind != JsonValueKind.String) {
            goal = string.Empty;
            return "goal 必须是字符串";
        }
        goal = (value.GetString() ?? string.Empty).Trim();
        return null;
    }

    private static string? ReadHint(JsonElement value, out CompactionStrategyHint hint) {
        if (value.ValueKind != JsonValueKind.String) {
            hint = CompactionStrategyHint.Auto;
            return "strategy 必须是字符串";
        }
        return TryParseHint(value.GetString(), out hint)
            ? null
            : "strategy 仅支持 auto|claude-code|map-reduce|handoff";
    }

    private static string? ReadTargetTokens(JsonElement value, out int? targetTokens) {
        targetTokens = null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var tokens)
            || tokens < MinTargetTokens || tokens > MaxTargetTokens)
            return $"targetTokens 必须是 {MinTargetTokens}–{MaxTargetTokens} 的整数";
        targetTokens = tokens;
        return null;
    }

    /// <summary>构建传给摘要生成的自定义指令（拼接目标、重点、保护锚点与目标预算）。</summary>
    /// <param name="proposal">压缩提案。</param>
    /// <returns>指令文本。</returns>
    public static string BuildCustomInstructions(CompactionProposal proposal) {
        ArgumentNullException.ThrowIfNull(proposal);
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(proposal.Goal)) parts.Add(proposal.Goal);
        if (proposal.Focus.Count > 0) parts.Add("重点关注: " + string.Join("；", proposal.Focus));
        if (proposal.Preserve.Count > 0) parts.Add("必须保留: " + string.Join("；", proposal.Preserve));
        if (proposal.TargetTokens is { } target) parts.Add($"目标 token: {target}");
        return string.Join("\n", parts);
    }

    /// <summary>解析策略名称到策略建议；未知值返回 false。</summary>
    /// <param name="value">策略字符串。</param>
    /// <param name="hint">解析结果。</param>
    /// <returns>合法返回 true。</returns>
    public static bool TryParseHint(string? value, out CompactionStrategyHint hint) {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant().Replace("_", "-")) {
            case "":
            case "auto":
                hint = CompactionStrategyHint.Auto;
                return true;
            case "claude-code":
            case "claude":
            case "claudecode":
                hint = CompactionStrategyHint.ClaudeCode;
                return true;
            case "map-reduce":
            case "mapreduce":
            case "map":
                hint = CompactionStrategyHint.MapReduce;
                return true;
            case "handoff":
                hint = CompactionStrategyHint.Handoff;
                return true;
            default:
                hint = CompactionStrategyHint.Auto;
                return false;
        }
    }

    private static string? ReadStringList(string fieldName, JsonElement value, List<string> values) {
        if (value.ValueKind == JsonValueKind.String) {
            var single = NormalizeItem(value.GetString());
            if (single.Length > 0) values.Add(single);
            return null;
        }
        if (value.ValueKind != JsonValueKind.Array) return $"{fieldName} 必须是字符串数组";
        foreach (var item in value.EnumerateArray()) {
            if (item.ValueKind != JsonValueKind.String) return $"{fieldName} 数组元素必须是字符串";
            if (values.Count >= MaxItemsPerField) return $"{fieldName} 最多 {MaxItemsPerField} 项";
            var normalized = NormalizeItem(item.GetString());
            if (normalized.Length > 0) values.Add(normalized);
        }
        return null;
    }

    private static string NormalizeItem(string? raw) {
        var value = (raw ?? string.Empty).Trim();
        return value.Length > MaxItemLength ? value[..MaxItemLength] : value;
    }

    private static CompactionInstructionParseResult Invalid(string error) => new() {
        IsStructured = true,
        Error = error,
    };
}

/// <summary>压缩提案策略裁定结果。</summary>
/// <param name="Strategy">实际采用的策略。</param>
/// <param name="Warning">被忽略的建议等非致命提示。</param>
public sealed record CompactionStrategyResolution(CompactionStrategy Strategy, string? Warning);

/// <summary>压缩提案策略边界（DSG085）— 策略建议只在与当前生效策略一致时接受，否则忽略并记为 warning。</summary>
public static class CompactionProposalPolicy {
    /// <summary>裁定本次压缩实际使用的策略。</summary>
    /// <param name="activeStrategy">当前生效策略。</param>
    /// <param name="proposal">压缩提案。</param>
    /// <returns>裁定结果。</returns>
    public static CompactionStrategyResolution ResolveStrategy(
        CompactionStrategy activeStrategy,
        CompactionProposal? proposal) {
        if (proposal is null || proposal.StrategyHint == CompactionStrategyHint.Auto) {
            return new CompactionStrategyResolution(activeStrategy, null);
        }
        var hintStrategy = proposal.StrategyHint switch {
            CompactionStrategyHint.MapReduce => CompactionStrategy.MapReduce,
            CompactionStrategyHint.Handoff => CompactionStrategy.Handoff,
            _ => CompactionStrategy.ClaudeCode,
        };
        if (hintStrategy == activeStrategy) {
            return new CompactionStrategyResolution(activeStrategy, null);
        }
        var warning = $"策略建议 {StrategyName(hintStrategy)} 与当前生效策略 {StrategyName(activeStrategy)} 不一致，已忽略并沿用当前策略";
        return new CompactionStrategyResolution(activeStrategy, warning);
    }

    /// <summary>把提案拼成摘要/折叠提示词附加指引；空提案返回空串。</summary>
    /// <param name="proposal">压缩提案。</param>
    /// <returns>指引文本；空提案为空串。</returns>
    public static string BuildPromptGuidance(CompactionProposal? proposal) {
        if (proposal is null || proposal.IsEmpty) return string.Empty;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(proposal.Goal)) parts.Add($"压缩目标: {proposal.Goal}");
        if (proposal.Focus.Count > 0) parts.Add("重点关注: " + string.Join("；", proposal.Focus));
        if (proposal.Preserve.Count > 0) parts.Add("必须保留以下内容（原文或可定位引用）: " + string.Join("；", proposal.Preserve));
        if (proposal.TargetTokens is { } target) parts.Add($"目标 token 上限: {target}");
        return parts.Count == 0 ? string.Empty : "【压缩提案指引】\n" + string.Join("\n", parts);
    }

    private static string StrategyName(CompactionStrategy strategy) => strategy switch {
        CompactionStrategy.MapReduce => "map-reduce",
        CompactionStrategy.Handoff => "handoff",
        _ => "claude-code",
    };
}
