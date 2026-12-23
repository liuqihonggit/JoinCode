namespace Core.Memdir;

/// <summary>
/// 元记忆固定预算服务 — 读写工作目录下的规范元记忆文件（<c>.jcc/MEMORY.md</c>）。
/// 路径与字符口径唯一来源是 <see cref="MetaMemoryContract"/>；读侧超限由提示词段截断并告警，写侧超限绝对拒绝且不落盘。
/// </summary>
public interface IMetaMemoryService {
    /// <summary>当前固定字符预算（Unicode 字符，来自参数 <c>MetaMemory.MaxChars</c>，默认 40000）。</summary>
    int MaxChars { get; }

    /// <summary>当前工作目录下的元记忆规范路径（完整路径）。</summary>
    string FilePath { get; }

    /// <summary>读取元记忆快照（不存在时 Exists=false，内容为空串）。</summary>
    Task<MetaMemorySnapshot> ReadSnapshotAsync(CancellationToken ct = default);

    /// <summary>整篇覆盖写入元记忆；超过 <see cref="MaxChars"/> 个字符时写入失败且文件保持不变。</summary>
    Task<MetaMemoryWriteResult> WriteAsync(string content, CancellationToken ct = default);
}

/// <summary>元记忆读取快照。</summary>
/// <param name="Exists">文件是否存在。</param>
/// <param name="Content">完整内容（不存在时为空串）。</param>
/// <param name="CharCount">Unicode 字符数。</param>
/// <param name="MaxChars">当前字符预算。</param>
/// <param name="Exceeded">是否超出预算。</param>
public sealed record MetaMemorySnapshot(bool Exists, string Content, int CharCount, int MaxChars, bool Exceeded);

/// <summary>元记忆写入结果。</summary>
/// <param name="Success">是否写入成功。</param>
/// <param name="CharCount">本次提交内容的 Unicode 字符数。</param>
/// <param name="MaxChars">当前字符预算。</param>
/// <param name="PreviousCharCount">写入前文件的 Unicode 字符数。</param>
/// <param name="Message">面向调用方（LLM）的提示文本。</param>
public sealed record MetaMemoryWriteResult(bool Success, int CharCount, int MaxChars, int PreviousCharCount, string Message);