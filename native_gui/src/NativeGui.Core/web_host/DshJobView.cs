namespace JoinCode.Gui.WebHost;

/// <summary>任务只读投影（DSH JobView）</summary>
internal sealed class DshJobView {
    /// <summary>任务 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>任务种类（subagent / tool / bash）</summary>
    public string Kind { get; set; } = "subagent";
    /// <summary>一行标签</summary>
    public string Label { get; set; } = "";
    /// <summary>所属会话</summary>
    public string? Owner { get; set; }
    /// <summary>模型可见输出上限（自有引擎不限）</summary>
    public int? OutputLimitBytes { get; set; }
    /// <summary>running / stopping / completed / killed / failed</summary>
    public string Status { get; set; } = "running";
    /// <summary>实时进度行</summary>
    public string? Progress { get; set; }
    /// <summary>终态原因</summary>
    public string? Detail { get; set; }
    /// <summary>注册时间（Unix 毫秒）</summary>
    public long StartedAt { get; set; }
    /// <summary>结束时间（Unix 毫秒，运行中缺省）</summary>
    public long? FinishedAt { get; set; }
    /// <summary>输出环坐标</summary>
    public DshJobOutputInfo Output { get; set; } = new();
}
