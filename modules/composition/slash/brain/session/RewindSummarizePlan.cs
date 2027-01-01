namespace JoinCode.ChatCommands;

/// <summary>
/// 概括到此（<c>/rewind summarize &lt;n&gt;</c>）的边界校验与回执文案 — 纯函数，供命令层与真机探针共用。
/// </summary>
public static class RewindSummarizePlan {
    /// <summary>
    /// 校验对话边界 — 前 <paramref name="boundary"/> 条消息被压成摘要，其余原样保留。
    /// </summary>
    /// <param name="boundary">边界消息数（从 1 起，最大值等于对话消息总数）。</param>
    /// <param name="dialogueCount">当前对话消息总数（不含系统提示词）。</param>
    /// <returns>不合法时返回面向用户的错误说明；合法时返回 <see langword="null"/>。</returns>
    public static string? ValidateBoundary(int boundary, int dialogueCount) {
        if (dialogueCount <= 0) return "当前没有可概括的对话";
        if (boundary < 1) return $"无效消息索引: {boundary}（必须为正整数）";
        if (boundary > dialogueCount) return $"消息索引 {boundary} 超出范围 [1, {dialogueCount}]";
        return null;
    }

    /// <summary>
    /// 完成回执 — 回执子开关关闭时只回「已概括到此」，开启时带概括条数、保留条数与当前总条数。
    /// </summary>
    /// <param name="report">回执子开关是否开启。</param>
    /// <param name="summarized">被压成摘要的消息条数。</param>
    /// <param name="kept">原样保留的消息条数。</param>
    /// <returns>回执文本。</returns>
    public static string FormatReceipt(bool report, int summarized, int kept) =>
        report
            ? $"已概括到此：前 {summarized} 条消息压成 1 条摘要，保留 {kept} 条消息（当前共 {kept + 1} 条）"
            : "已概括到此";
}
