namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 文件快照，记录某一时刻的文件内容
/// </summary>
public sealed class FileSnapshot {
    /// <summary>
    /// 快照内容
    /// </summary>
    public required string Content { get; init; }

    /// <summary>
    /// 快照生成时间戳
    /// </summary>
    public required DateTime Timestamp { get; init; }

    /// <summary>
    /// 文件路径（已规范化）
    /// </summary>
    public required string FilePath { get; init; }
}
