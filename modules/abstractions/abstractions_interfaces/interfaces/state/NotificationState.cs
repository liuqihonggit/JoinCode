namespace JoinCode.Abstractions.State;

/// <summary>
/// 通知状态
/// </summary>
public sealed record NotificationState {
    /// <summary>
    /// 通知 ID
    /// </summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// 通知类型
    /// </summary>
    public NotificationType Type { get; init; } = NotificationType.Info;

    /// <summary>
    /// 通知标题
    /// </summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// 通知内容
    /// </summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 过期时间
    /// </summary>
    public DateTime? ExpiresAt { get; init; }
}
