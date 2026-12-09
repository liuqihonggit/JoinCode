namespace JoinCode.Gui.WebHost;

/// <summary>任务输出环坐标（DSH 契约）</summary>
internal sealed class DshJobOutputInfo {
    /// <summary>下一块的绝对字节偏移</summary>
    public long Total { get; set; }
    /// <summary>最早保留的字节偏移（保留策略丢头时大于 0）</summary>
    public long Earliest { get; set; }
    /// <summary>溢出文件路径（自有引擎不产生）</summary>
    public List<string> SpillPaths { get; set; } = [];
}
