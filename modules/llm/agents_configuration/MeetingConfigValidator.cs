namespace Core.Agents;

/// <summary>
/// 一条配置错误 — 错误诱导四要素：出问题的字段、期望形态、实际值、怎么改（DSG061）。
/// </summary>
public sealed record MeetingConfigError {
    /// <summary>出错字段的点路径（如 <c>members[1].endpoint</c>）。</summary>
    public required string Field { get; init; }
    /// <summary>实际值摘要（敏感字段只示形态，不回显内容）。</summary>
    public required string Actual { get; init; }
    /// <summary>期望形态。</summary>
    public required string Expected { get; init; }
    /// <summary>处置建议。</summary>
    public required string Fix { get; init; }

    /// <summary>单行可读消息（失败诊断直接展示）。</summary>
    public string FormattedMessage => $"{Field}: {Expected}；实际 {Actual}。处置: {Fix}";
}

/// <summary>校验结论 — 失败时 <see cref="Errors"/> 非空，调用方按 fail-closed 拒绝加载。</summary>
public sealed record MeetingConfigValidation {
    /// <summary>是否为有效配置（无错误）。</summary>
    public bool IsValid => Errors.Count == 0;
    /// <summary>错误清单（按字段顺序）。</summary>
    public IReadOnlyList<MeetingConfigError> Errors { get; init; } = [];

    /// <summary>把错误清单拼成多行诊断。</summary>
    public string FormattedErrors => string.Join("\n", Errors.Select(e => e.FormattedMessage));
}

/// <summary>
/// <c>meeting.json</c> 校验器 — 零 IO 纯静态逻辑（ADR 0186），可确定性单测（DSG061）。
/// <para>供应商是否已启用属于外部事实，经 <c>isProviderKnown</c> 注入，本类不读全局目录。</para>
/// </summary>
public static class MeetingConfigValidator {
    /// <summary>会议总池默认预算（USD）— 与 MeetingBudget.TotalUsd 缺省一致。</summary>
    public static readonly decimal DefaultBudgetUsd = FeatureFlagCatalog.GetDecimal("MeetingConfigValidator.DefaultBudgetUsd"); // yaml默认 200m

    /// <summary>轮盘水位线默认阈值 — 与 RoundRobinScheduler.DefaultWaterlineThreshold 一致。</summary>
    public static readonly int DefaultWaterline = FeatureFlagCatalog.GetInt("MeetingConfigValidator.DefaultWaterline"); // yaml默认 3

    /// <summary>发言模式合法取值。</summary>
    private static readonly string[] s_validModes = ["free_chat", "round_robin"];

    /// <summary>
    /// 校验整份配置。
    /// </summary>
    /// <param name="config">待校验配置。</param>
    /// <param name="isProviderKnown">供应商是否命中已启用节点；null 表示不做该检查（纯语法校验）。</param>
    /// <returns>校验结论，含全部错误而非首个错误。</returns>
    public static MeetingConfigValidation Validate(MeetingConfig config, Func<string, bool>? isProviderKnown = null) {
        var errors = new List<MeetingConfigError>();

        if (string.IsNullOrWhiteSpace(config.MeetingName)) {
            errors.Add(Error("meeting_name", "空", "非空字符串", "补上会议名称，它同时用作团队名"));
        }

        if (!string.IsNullOrWhiteSpace(config.SpeakingMode) && !s_validModes.Contains(config.SpeakingMode.Trim())) {
            errors.Add(Error("speaking_mode", config.SpeakingMode, "free_chat 或 round_robin", "删掉该字段走默认，或改为合法取值"));
        }

        if (config.Waterline is { } waterline && waterline <= 0) {
            errors.Add(Error("waterline", waterline.ToString(), "正整数（缺省 3）", "删掉该字段走默认，或填正数"));
        }

        if (config.BudgetUsd is { } budget && budget <= 0m) {
            errors.Add(Error("budget_usd", budget.ToString("0.##"), "正数（缺省 200）", "删掉该字段走默认 200，或填正数"));
        }

        if (config.Members.Count == 0) {
            errors.Add(Error("members", "空数组", "至少 1 个成员", "补上参会成员及其模型/端点"));
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < config.Members.Count; i++) {
            ValidateMember(config.Members[i], $"members[{i}]", seenIds, isProviderKnown, errors);
        }

        return new MeetingConfigValidation { Errors = errors };
    }

    private static void ValidateMember(
        MeetingMemberConfig member,
        string path,
        HashSet<string> seenIds,
        Func<string, bool>? isProviderKnown,
        List<MeetingConfigError> errors) {
        if (string.IsNullOrWhiteSpace(member.Id)) {
            errors.Add(Error($"{path}.id", "空", "非空成员 ID", "补上成员 ID（会议内唯一）"));
        } else if (!seenIds.Add(member.Id.Trim())) {
            errors.Add(Error($"{path}.id", member.Id, "会议内唯一", "改名避免与他人重名"));
        }

        if (string.IsNullOrWhiteSpace(member.Model)) {
            errors.Add(Error($"{path}.model", "空", "非空模型 ID（如 deepseek-chat）", "补上模型 ID"));
        }

        if (string.IsNullOrWhiteSpace(member.Provider)) {
            errors.Add(Error($"{path}.provider", "空", "非空供应商标识（如 openai-compatible）", "补上供应商并确保已启用"));
        } else if (isProviderKnown is not null && !isProviderKnown(member.Provider.Trim())) {
            errors.Add(Error($"{path}.provider", member.Provider, "命中 llm-providers 契约的已启用节点", "改用已启用的供应商，或先启用该供应商"));
        }

        if (string.IsNullOrWhiteSpace(member.Endpoint)) {
            errors.Add(Error($"{path}.endpoint", "空", "http(s)://host[:port]/path", "补上端点（反向代理地址可直接填，端口任意）"));
        } else if (!IsAbsoluteHttpUrl(member.Endpoint)) {
            errors.Add(Error($"{path}.endpoint", member.Endpoint, "http(s)://host[:port]/path，可带任意端口", "补上 scheme 与主机，例如 http://127.0.0.1:8001/v1"));
        }

        if (string.IsNullOrWhiteSpace(member.ApiKeyEnv)) {
            errors.Add(Error($"{path}.api_key_env", "空", "环境变量名", "填环境变量名；免校验反代也要填名字，值可为空串"));
        } else if (!IsEnvVarName(member.ApiKeyEnv)) {
            errors.Add(Error($"{path}.api_key_env", Mask(member.ApiKeyEnv), "仅含字母/数字/下划线的环境变量名", "改成变量名（如 ALICE_API_KEY），不要把密钥明文写进配置"));
        }

        if (member.QuotaUsd is { } quota && quota < 0m) {
            errors.Add(Error($"{path}.quota_usd", quota.ToString("0.##"), "非负数或 null", "填 0 以上金额，或删掉该字段只用会议总池"));
        }
    }

    private static bool IsAbsoluteHttpUrl(string raw) =>
        Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrEmpty(uri.Host);

    private static bool IsEnvVarName(string raw) {
        var value = raw.Trim();
        if (value.Length == 0 || value.Length > 64) return false;
        foreach (var ch in value) {
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '_') return false;
        }
        return !char.IsAsciiDigit(value[0]);
    }

    private static string Mask(string raw) =>
        raw.Length <= 4 ? "***" : $"{raw[..2]}***{raw[^2..]}（疑似明文密钥）";

    private static MeetingConfigError Error(string field, string actual, string expected, string fix) =>
        new() { Field = field, Actual = actual, Expected = expected, Fix = fix };
}
