namespace Core.Memdir;

/// <summary>
/// 项目记忆索引与主题服务 — ADR 0249 唯一写入口（<c>memory_topic_write</c> / <c>memory_topic_archive</c>）。
/// 索引 <c>.jcc/memory/MEMORY.md</c> 受固定字符预算硬约束，主题 <c>.jcc/memory/&lt;slug&gt;.md</c> 按需读取。
/// </summary>
public interface IMemoryTopicService {
    /// <summary>当前项目记忆索引完整路径。</summary>
    string IndexPath { get; }

    /// <summary>写入或更新主题并重建索引；索引超限时整体失败且不落盘。</summary>
    Task<MemoryTopicFiles.TopicWriteResult> WriteTopicAsync(
        string slug,
        string title,
        string summary,
        string content,
        string? type = null,
        CancellationToken ct = default);

    /// <summary>归档主题（移动到 archive）并从索引移除。</summary>
    Task<MemoryTopicFiles.TopicWriteResult> ArchiveTopicAsync(string slug, CancellationToken ct = default);
}

/// <summary>项目记忆索引与主题服务实现。</summary>
public sealed class MemoryTopicService : ServiceEntity, IMemoryTopicService {
    private readonly IFileSystem _fs;

    /// <summary>构造主题记忆服务。</summary>
    /// <param name="fs">文件系统抽象。</param>
    public MemoryTopicService(IFileSystem fs) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
    }

    /// <inheritdoc />
    public string IndexPath => MetaMemoryContract.ResolveIndexPath(_fs.GetCurrentDirectory());

    /// <inheritdoc />
    public Task<MemoryTopicFiles.TopicWriteResult> WriteTopicAsync(
        string slug,
        string title,
        string summary,
        string content,
        string? type = null,
        CancellationToken ct = default) =>
        MemoryTopicFiles.WriteTopicAsync(_fs, _fs.GetCurrentDirectory(), slug, title, summary, type, content, ct);

    /// <inheritdoc />
    public Task<MemoryTopicFiles.TopicWriteResult> ArchiveTopicAsync(string slug, CancellationToken ct = default) =>
        MemoryTopicFiles.ArchiveTopicAsync(_fs, _fs.GetCurrentDirectory(), slug, ct);
}