namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 项目记忆索引加载上限检查 — 对齐 Claude Code 2.1.354：索引超 200 行 / 25KB 时给出可展示的告警文本。
/// <para>行数 / UTF-8 字节与软上限沿用 MetaMemoryContract 的既有口径（MetaMemory.SoftMaxLines / SoftMaxBytes），
/// 索引优先读分层目录 <c>.jcc/memory/MEMORY.md</c>，缺失时兜底旧扁平 <c>.jcc/MEMORY.md</c>。</para>
/// </summary>
public static class MemoryIndexCap {
    /// <summary>
    /// 检查项目记忆索引是否超出加载上限；超限返回告警文本，未超限 / 索引不存在 / IO 失败返回 null。
    /// </summary>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="cwd">当前工作目录。</param>
    /// <returns>告警文本或 null。</returns>
    public static async Task<string?> DescribeAsync(IFileSystem fs, string cwd) {
        if (fs is null || string.IsNullOrWhiteSpace(cwd))
            return null;

        try {
            string display;
            string content;
            var indexPath = MetaMemoryContract.ResolveIndexPath(cwd);
            var legacyPath = MetaMemoryContract.ResolvePath(cwd);
            if (fs.FileExists(indexPath)) {
                display = MetaMemoryContract.GetIndexDisplayPath();
                content = await fs.ReadAllTextAsync(indexPath, CancellationToken.None).ConfigureAwait(false);
            } else if (fs.FileExists(legacyPath)) {
                display = MetaMemoryContract.GetDisplayPath();
                content = await fs.ReadAllTextAsync(legacyPath, CancellationToken.None).ConfigureAwait(false);
            } else {
                return null;
            }

            var lines = MetaMemoryContract.CountLines(content);
            var bytes = MetaMemoryContract.CountUtf8Bytes(content);
            var softLines = MetaMemoryContract.GetSoftMaxLines();
            var softBytes = MetaMemoryContract.GetSoftMaxBytes();
            if (lines <= softLines && bytes <= softBytes)
                return null;

            var kb = bytes / 1024.0;
            var softKb = softBytes / 1024.0;
            return $"项目记忆索引 {display} 超出加载上限：当前 {lines} 行 / {kb:0.0}KB，上限 {softLines} 行 / {softKb:0.0}KB。可执行 /memory cleanup 整理。";
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) {
            return null;
        }
    }
}
