namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// Tracks file read state for write-before-read validation.
/// Mirrors TS FileStateCache - ensures files are read before being written/edited.
/// </summary>
public interface IFileStateCache {
    /// <summary>
    /// Record that a file has been read at the given timestamp.
    /// </summary>
    void RecordRead(string filePath, string content, long timestampMs, int? offset = null, int? limit = null, bool isPartialView = false);

    /// <summary>
    /// Check if a file has been read.
    /// </summary>
    bool HasBeenRead(string filePath);

    /// <summary>
    /// Get the last read timestamp for a file (milliseconds since epoch).
    /// Returns null if the file has not been read.
    /// </summary>
    long? GetReadTimestampMs(string filePath);

    /// <summary>
    /// Get the content that was read for a file.
    /// Returns null if the file has not been read.
    /// </summary>
    string? GetReadContent(string filePath);

    /// <summary>
    /// Get the full read state for a file.
    /// Returns null if the file has not been read.
    /// 对齐 TS: readFileState.get() — 用于去重判断
    /// </summary>
    FileReadState? GetReadState(string filePath);

    /// <summary>
    /// Clear the read state for a specific file.
    /// </summary>
    void Invalidate(string filePath);

    /// <summary>
    /// Clear all read states.
    /// </summary>
    void Clear();

    /// <summary>
    /// Deep clone this cache instance — children get independent state.
    /// Mirrors TS: cloneFileStateCache(parentCache).
    /// </summary>
    IFileStateCache Clone();
}

/// <summary>
/// Represents the state of a file that has been read.
/// </summary>
public sealed record FileReadState {
    /// <summary>获取文件内容。</summary>
    public required string Content { get; init; }
    /// <summary>获取读取时间戳（毫秒）。</summary>
    public required long TimestampMs { get; init; }
    /// <summary>获取偏移量。</summary>
    public int? Offset { get; init; }
    /// <summary>获取读取限制。</summary>
    public int? Limit { get; init; }
    /// <summary>获取是否为部分视图。</summary>
    public bool IsPartialView { get; init; }
    /// <summary>完整读取的内容字节数（部分读为 0；DSG072 指纹）。</summary>
    public long SizeBytes { get; init; }
    /// <summary>完整读取内容的 SHA-256（部分读/旧状态为 null；DSG072 指纹）。</summary>
    public string? ContentHash { get; init; }
}