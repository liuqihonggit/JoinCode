namespace JoinCode.ChatCommands;

/// <summary>
/// 共享澄清契约（TASK368）— 完成标记、退出命令与默认路径图文件名约定。
/// <para>
/// <c>/ask</c>（别名 <c>/??</c>）与 <c>/goal</c> 的澄清共用本契约：CLI 循环、headless 单轮与 TUI 澄清模式
/// 都只认这里的值，改协议只改一处。
/// </para>
/// </summary>
public static class ClarificationContract {
    /// <summary>需求已明确的完成标记 — LLM 输出此标记即表示澄清完成（提示词与宿主的协议契约，变更需同步）。</summary>
    public const string DoneMarker = "【需求已明确】";

    /// <summary>目标项目没有文档约定时的默认实现路径图文件名模板。</summary>
    public const string DefaultPathDiagramFilePattern = "实现路径-<任务名>.md";

    /// <summary>退出澄清模式的命令（大小写不敏感 + 两端空白容忍）。</summary>
    private static readonly FrozenSet<string> ExitCommands = FrozenSet.Create("/end", "/done", "/exit", "/quit");

    /// <summary>判断用户输入是否为退出澄清模式的命令。</summary>
    /// <param name="input">用户输入。</param>
    /// <returns>是退出命令时返回 true。</returns>
    public static bool IsExitCommand(string input) {
        var trimmed = input.Trim().ToLowerInvariant();
        return ExitCommands.Contains(trimmed);
    }
}