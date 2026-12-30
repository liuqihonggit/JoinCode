namespace JoinCode.Abstractions.Models.Agent;

/// <summary>
/// 提示词里的一条历史发言（发送者 + 正文）— DSG061 真实发言链路。
/// </summary>
public sealed record MeetingPromptLine {
    /// <summary>发送者 AgentId。</summary>
    public required AgentId SenderId { get; init; }

    /// <summary>发言正文。</summary>
    public required string Content { get; init; }
}

/// <summary>
/// 回合提示词输入 — 由编排层从房间快照投影而来，纯数据零 IO。
/// </summary>
public sealed record MeetingTurnPromptInput {
    /// <summary>本轮被点名者 AgentId。</summary>
    public required AgentId SpeakerId { get; init; }

    /// <summary>当前轮次（从 1 起）。</summary>
    public int Round { get; init; }

    /// <summary>当前水位线（本轮累计新消息数）。</summary>
    public int Waterline { get; init; }

    /// <summary>水位线阈值。</summary>
    public int WaterlineThreshold { get; init; }

    /// <summary>团队 ID（可空，只用于提示词标注）。</summary>
    public TeamId? TeamId { get; init; }

    /// <summary>会议名称（可空）。</summary>
    public string? MeetingName { get; init; }

    /// <summary>预算简报行（<c>MeetingBrief.Build</c> 产出）。</summary>
    public IReadOnlyList<string> BriefLines { get; init; } = Array.Empty<string>();

    /// <summary>最近发言（时间升序），由调用方限制条数。</summary>
    public IReadOnlyList<MeetingPromptLine> RecentMessages { get; init; } = Array.Empty<MeetingPromptLine>();
}

/// <summary>
/// 回合提示词零件（DSG061）— 把被点名者的上下文、水位线、预算、三个选项组装成一次真实 LLM 请求的提示词。
/// <para>
/// 纯静态逻辑（ADR 0186）：不读环境、不碰文件、不做 IO，可确定性单测。
/// 输出必须让模型能以固定前缀回答，供 <see cref="SpeechReplyParser"/> 解析；
/// 「沉默是一等公民」在这里显式写进规则，避免模型把 PASS 当成失败。
/// </para>
/// </summary>
public static class MeetingTurnPrompt {
    /// <summary>单条历史发言在提示词中的最大保留字符数（避免上下文爆炸）。</summary>
    public static readonly int MaxContentChars = FeatureFlagCatalog.GetInt("MeetingTurnPrompt.MaxContentChars"); // yaml默认 400

    /// <summary>三选项协议说明（提示词固定段）。</summary>
    public const string Instructions = """
        你是本场会议的成员之一。现在轮到你发言。请严格只输出以下三种格式之一，不要解释你的选择、不要输出多余说明：

        SPEAK: <你的发言正文>
        PASS
        YIELD: <把机会让给下一位的理由>

        规则：
        1. 有实质观点、能推进议题时才用 SPEAK；没干货就用 PASS 单独一行 —— 沉默是正当选择，不算缺席，轮盘会照常前进。
        2. 若本轮话题与你职责无关，或已有更合适的成员回答过，用 YIELD 把机会让给下一位。
        3. 不要复述这些规则，不要输出格式以外的内容。

        """;

    /// <summary>
    /// 组装回合提示词。
    /// </summary>
    /// <param name="input">回合输入（房间快照投影）。</param>
    /// <returns>可直接作为 user 消息发送的提示词文本。</returns>
    public static string Build(MeetingTurnPromptInput input) {
        ArgumentNullException.ThrowIfNull(input);

        var builder = new StringBuilder(1024);
        var name = string.IsNullOrWhiteSpace(input.MeetingName) ? "会议" : input.MeetingName;

        builder.Append("【本场会议】").Append(name);
        if (input.TeamId is { IsEmpty: false } roomTeamId) {
            builder.Append("（房间 ").Append(roomTeamId).Append('）');
        }
        builder.AppendLine();

        builder.Append("【本轮】第 ").Append(input.Round).Append(" 轮，现在轮到 ").Append(input.SpeakerId).Append(" 发言")
            .Append("；沉默水位 ").Append(input.Waterline).Append('/').Append(input.WaterlineThreshold)
            .AppendLine(input.Waterline >= input.WaterlineThreshold && input.WaterlineThreshold > 0
                ? "（已有新内容待你回应）"
                : "（本轮还没有新内容）");

        if (input.BriefLines.Count > 0) {
            builder.AppendLine("【会议预算与成员状态】");
            foreach (var line in input.BriefLines) {
                builder.Append("- ").AppendLine(line);
            }
        }

        if (input.RecentMessages.Count > 0) {
            builder.AppendLine("【最近发言】");
            foreach (var message in input.RecentMessages) {
                builder.Append('-').Append(' ').Append(message.SenderId).Append(": ")
                    .AppendLine(Truncate(message.Content));
            }
        }

        builder.AppendLine();
        builder.Append(Instructions);
        builder.Append("现在轮到 ").Append(input.SpeakerId).Append("。请只输出 SPEAK: / PASS / YIELD: 三者之一。");
        return builder.ToString();
    }

    /// <summary>按字符数截断长发言，超出部分以省略标记收尾。</summary>
    private static string Truncate(string? content) {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        return content.Length <= MaxContentChars
            ? content
            : string.Concat(content.AsSpan(0, MaxContentChars), "…（已截断）");
    }
}

/// <summary>
/// 解析后的发言草稿 — <see cref="SpeechChoice"/> + 正文 + 解析说明（JCC10011：公开签名禁元组）。
/// </summary>
public sealed record SpeechDraft {
    /// <summary>解析出的选择。</summary>
    public SpeechChoice Choice { get; init; } = SpeechChoice.StaySilent;

    /// <summary>发言正文（仅 Speak 时非空；Yield 时为转交理由）。</summary>
    public string? Content { get; init; }

    /// <summary>解析说明 — 记录是否命中约定格式，便于诊断模型不守格式的情况。</summary>
    public string Note { get; init; } = string.Empty;
}

/// <summary>
/// 发言回复解析零件（DSG061）— 把模型回复还原成 <see cref="SpeechChoice"/> + 正文。
/// <para>
/// 纯静态逻辑，零 IO。设计取舍：**不合约定格式时按整段发言处理而不是判失败**，
/// 因为真实端点（尤其小模型/自建反代）不保证守格式，丢内容比丢格式更糟；
/// 只有「空内容」才降级为沉默。
/// </para>
/// </summary>
public static class SpeechReplyParser {
    /// <summary>发言选项标记。</summary>
    public const string SpeakToken = "SPEAK";

    /// <summary>沉默选项标记。</summary>
    public const string PassToken = "PASS";

    /// <summary>让贤选项标记。</summary>
    public const string YieldToken = "YIELD";

    /// <summary>
    /// 解析模型回复。
    /// </summary>
    /// <param name="reply">模型返回的文本（可空）。</param>
    /// <returns>发言草稿；空回复降级为沉默。</returns>
    public static SpeechDraft Parse(string? reply) {
        var text = reply?.Trim();
        if (string.IsNullOrEmpty(text)) {
            return new SpeechDraft { Choice = SpeechChoice.StaySilent, Note = "模型返回空内容，按沉默处理" };
        }

        var newlineIndex = text.IndexOf('\n', StringComparison.Ordinal);
        var firstLine = newlineIndex >= 0 ? text[..newlineIndex] : text;
        var rest = newlineIndex >= 0 ? text[(newlineIndex + 1)..].Trim() : string.Empty;
        var head = Normalize(firstLine);

        if (HasTokenPrefix(head, PassToken)) {
            return new SpeechDraft {
                Choice = SpeechChoice.StaySilent,
                Note = "命中 PASS：无干货，主动沉默",
            };
        }

        if (HasTokenPrefix(head, YieldToken)) {
            var reason = string.Concat(StripColon(head, YieldToken), rest.Length > 0 ? "\n" + rest : string.Empty).Trim();
            return new SpeechDraft {
                Choice = SpeechChoice.Yield,
                Content = reason.Length > 0 ? reason : null,
                Note = "命中 YIELD：主动让贤给下一位",
            };
        }

        if (HasTokenPrefix(head, SpeakToken) && head.Length > SpeakToken.Length && head[SpeakToken.Length] is ':' or '：') {
            var body = string.Concat(head[(SpeakToken.Length + 1)..].Trim(), rest.Length > 0 ? "\n" + rest : string.Empty).Trim();
            return body.Length > 0
                ? new SpeechDraft { Choice = SpeechChoice.Speak, Content = body, Note = "命中 SPEAK：正文已提取" }
                : new SpeechDraft { Choice = SpeechChoice.StaySilent, Note = "SPEAK 前缀后无正文，按沉默处理" };
        }

        return new SpeechDraft {
            Choice = SpeechChoice.Speak,
            Content = text,
            Note = "未命中约定前缀，整段按发言处理（不丢内容）",
        };
    }

    /// <summary>去掉行首尾的 Markdown 装饰，避免模型把选项写成 <c>**PASS**</c> / <c>`YIELD:`</c>。</summary>
    private static string Normalize(string line) {
        var value = line.Trim();
        while (value.Length > 0 && (value[0] is '*' or '_' or '`' or '#' or '>' or '-' or ' ')) {
            value = value[1..].TrimStart();
        }
        while (value.Length > 0 && (value[^1] is '*' or '_' or '`' or ' ')) {
            value = value[..^1].TrimEnd();
        }
        return value;
    }

    /// <summary>判定是否以指定标记开头且标记后有边界（非字母数字），避免 PASSIVE 误判成 PASS。</summary>
    private static bool HasTokenPrefix(string head, string token) {
        if (!head.StartsWith(token, StringComparison.OrdinalIgnoreCase)) return false;
        if (head.Length == token.Length) return true;
        return !char.IsLetterOrDigit(head[token.Length]);
    }

    /// <summary>取标记后（跳过冒号）的剩余文本。</summary>
    private static string StripColon(string head, string token) {
        if (head.Length <= token.Length) return string.Empty;
        var rest = head[token.Length..].TrimStart();
        if (rest.Length > 0 && rest[0] is ':' or '：') {
            rest = rest[1..].TrimStart();
        }
        return rest;
    }
}
