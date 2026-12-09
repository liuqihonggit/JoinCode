namespace JoinCode.Gui.WebHost;

/// <summary>job/follow 流请求</summary>
internal sealed class DshJobFollowArgs {
    /// <summary>会话 ID（可空 = 无主任务）</summary>
    public string? SessionId { get; set; }
    /// <summary>任务 ID（引擎后台代理 ID 或托管工具任务 ID <c>tooltask-*</c>）</summary>
    public string JobId { get; set; } = "";
    /// <summary>续读字节偏移（缺省 = 最早保留位置）</summary>
    public long? From { get; set; }
}
