namespace JoinCode.Gui.WebHost;

/// <summary>对比块：lines 每行以 '+' / '-' / ' ' 开头（前端 hunkRows 依此配对行号）。</summary>
internal sealed class DshChangesHunk {
    /// <summary>旧侧起始行（1 基；纯新增为 0）</summary>
    public int OldStart { get; set; }
    /// <summary>旧侧行数</summary>
    public int OldLines { get; set; }
    /// <summary>新侧起始行（1 基；纯删除为 0）</summary>
    public int NewStart { get; set; }
    /// <summary>新侧行数</summary>
    public int NewLines { get; set; }
    /// <summary>带前缀的行内容</summary>
    public List<string> Lines { get; set; } = [];
}
