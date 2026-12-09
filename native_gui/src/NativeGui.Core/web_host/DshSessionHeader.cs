namespace JoinCode.Gui.WebHost;

/// <summary>会话头（快照携带）</summary>
internal sealed class DshSessionHeader {
    /// <summary>头版本</summary>
    public int Version { get; set; } = 1;
    /// <summary>会话身份</summary>
    public string Id { get; set; } = "";
    /// <summary>创建时间（毫秒时间戳）</summary>
    public long CreatedAt { get; set; }
    /// <summary>工作目录</summary>
    public string? Cwd { get; set; }
    /// <summary>是否由持久化记录播种（磁盘读回的会话恒为 true）</summary>
    public bool IsSeeded { get; set; } = true;
    /// <summary>代理预设</summary>
    public string? AgentPreset { get; set; }
}
