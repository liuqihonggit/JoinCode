
namespace Core.Prompts.Sections;

/// <summary>
/// REPL模式部分 - 交互式编程环境说明
/// </summary>
[PromptSection(Name = "repl_mode")]
public static class ReplModeSection {
    /// <summary>
    /// 获取 REPL 模式部分的提示词内容。当未启用 REPL 模式时返回 null。
    /// </summary>
    /// <returns>REPL 模式说明文本；若未启用 REPL 模式则返回 null。</returns>
    public static string? GetContent() {
        var isReplMode = PromptConfigSnapshot.Current.IsReplMode;
        if (!isReplMode) {
            return null;
        }

        return SectionResources.Render("repl_mode",
            ("file_read", FileToolNameEnumConstants.FileRead),
            ("file_write", FileToolNameEnumConstants.FileWrite),
            ("file_edit", FileToolNameEnumConstants.FileEdit),
            ("glob", SearchToolNameEnumConstants.Glob),
            ("grep", SearchToolNameEnumConstants.Grep),
            ("bash", ShellToolNameEnumConstants.Bash),
            ("agent", AgentToolNameEnumConstants.Agent));
    }

    /// <summary>
    /// 创建 REPL 模式 Section 实例（内容缓存）。
    /// </summary>
    /// <returns>REPL 模式 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("repl_mode", GetContent);
}