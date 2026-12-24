namespace JoinCode.CodeIndex.Embedding;

/// <summary>
/// 内存父文档存储 — 纯内存实现，无锁并发安全（ImmutableHamT + CAS）。
/// <para>父文档检索：向量库存小块，召回小块后通过 ParentChunkId 查此存储取父文档原文。</para>
/// <para>持久化通过 IKvStore（9LSM-Tree）存储，不再用 bin 文件。</para>
/// <para>读操作完全无锁 O(log₃₂ N) 查找；写操作 CAS 路径复制，读多写少场景最优。</para>
/// </summary>
public sealed class InMemoryParentDocumentStore : IParentDocumentStore, IIndexStore, IDisposable {

    private readonly IKvStoreLeaseFactory _factory;
    private ImmutableHamT<ChunkId, ParentDocument> _documents = ImmutableHamT<ChunkId, ParentDocument>.Empty;
    private ImmutableHamT<string, ImmutableHashSet<ChunkId>> _fileToDocs = ImmutableHamT<string, ImmutableHashSet<ChunkId>>.Empty;
    private int _disposed;
    private static readonly byte[] KeyParentDocs = System.Text.Encoding.UTF8.GetBytes("parent-docs");

    /// <summary>
    /// 构造内存父文档存储。
    /// </summary>
    /// <param name="factory">KV 存储租约工厂 — 用于持久化。</param>
    public InMemoryParentDocumentStore(IKvStoreLeaseFactory factory) {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <summary>索引类型标识。</summary>
    public IndexKind Kind => IndexKind.Parent;

    /// <summary>当前父文档数量。</summary>
    public int Count => Volatile.Read(ref _documents).Count;

    /// <summary>是否已就绪（有文档即就绪）。</summary>
    public bool IsReady => Count > 0;

    /// <summary>添加单个父文档。</summary>
    public void Add(ParentDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        AddCore(document.ChunkId, document, document.FilePath);
    }

    /// <summary>批量添加父文档。</summary>
    public void AddRange(IReadOnlyList<ParentDocument> documents) {
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0) return;
        CasRetry.Spin(ref _documents, current => {
            var updated = current;
            foreach (var doc in documents)
                updated = updated.SetItem(doc.ChunkId, doc);
            return updated;
        });
        CasRetry.Spin(ref _fileToDocs, current => {
            var updated = current;
            foreach (var doc in documents) {
                var existing = updated.TryGetValue(doc.FilePath, out var set) ? set : ImmutableHashSet<ChunkId>.Empty;
                updated = updated.SetItem(doc.FilePath, existing.Add(doc.ChunkId));
            }
            return updated;
        });
    }

    private void AddCore(ChunkId chunkId, ParentDocument doc, string filePath) {
        CasRetry.Spin(ref _documents, current => current.SetItem(chunkId, doc));
        CasRetry.Spin(ref _fileToDocs, current => {
            var existing = current.TryGetValue(filePath, out var set) ? set : ImmutableHashSet<ChunkId>.Empty;
            return current.SetItem(filePath, existing.Add(chunkId));
        });
    }

    /// <summary>按 ChunkId 获取父文档 — 不存在返回 null。无锁读取。</summary>
    public ParentDocument? Get(ChunkId chunkId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(chunkId.Value);
        return Volatile.Read(ref _documents).TryGetValue(chunkId, out var doc) ? doc : null;
    }

    /// <summary>删除单个父文档。</summary>
    public void Remove(ChunkId chunkId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(chunkId.Value);
        var doc = Get(chunkId);
        if (doc is null) return;
        CasRetry.Spin(ref _documents, current => current.Remove(chunkId));
        CasRetry.Spin(ref _fileToDocs, current => {
            if (!current.TryGetValue(doc.FilePath, out var docSet)) return current;
            var newSet = docSet.Remove(chunkId);
            return newSet.IsEmpty ? current.Remove(doc.FilePath) : current.SetItem(doc.FilePath, newSet);
        });
    }

    /// <summary>删除文件关联的所有父文档。</summary>
    public void RemoveFile(string filePath) {
        ArgumentNullException.ThrowIfNull(filePath);
        if (!Volatile.Read(ref _fileToDocs).TryGetValue(filePath, out var docIds)) return;
        CasRetry.Spin(ref _documents, current => current.RemoveRange(docIds));
        CasRetry.Spin(ref _fileToDocs, current => current.Remove(filePath));
    }

    /// <summary>清空所有父文档。</summary>
    public void Clear() {
        Volatile.Write(ref _documents, ImmutableHamT<ChunkId, ParentDocument>.Empty);
        Volatile.Write(ref _fileToDocs, ImmutableHamT<string, ImmutableHashSet<ChunkId>>.Empty);
    }

    /// <summary>
    /// 持久化父文档到 IKvStore（LSM-Tree）。
    /// </summary>
    /// <param name="dirPath">目标目录路径（保留接口兼容，KV 存储自管理目录）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task SaveAsync(string dirPath, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(dirPath);
        var snapshot = Volatile.Read(ref _documents);

        await using var ms = new MemoryStream();
        await using var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8);
        bw.Write(System.Text.Encoding.UTF8.GetBytes("PRTDOC1"));
        bw.Write(snapshot.Count);
        foreach (var (_, doc) in snapshot) {
            ct.ThrowIfCancellationRequested();
            WriteString(bw, doc.ChunkId.Value);
            WriteString(bw, doc.FilePath);
            WriteString(bw, doc.SymbolFqn);
            bw.Write(doc.StartLine);
            bw.Write(doc.EndLine);
            WriteString(bw, doc.SourceText);
            bw.Write(doc.IsTruncated);
        }
        bw.Flush();
        using var lease = await _factory.AcquireAsync().ConfigureAwait(false);
        await lease.PutAsync(KeyParentDocs, ms.ToArray(), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 从 IKvStore 加载父文档。
    /// </summary>
    /// <param name="dirPath">源目录路径（保留接口兼容）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>true 表示加载成功；false 表示数据不存在或格式不匹配。</returns>
    public async Task<bool> LoadAsync(string dirPath, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(dirPath);
        using var lease = await _factory.AcquireAsync().ConfigureAwait(false);
        var bytes = await lease.GetAsync(KeyParentDocs, ct).ConfigureAwait(false);
        if (bytes is null) return false;

        await using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, System.Text.Encoding.UTF8);
        var magic = System.Text.Encoding.UTF8.GetString(br.ReadBytes(7));
        if (magic != "PRTDOC1") return false;
        var count = br.ReadInt32();
        var docs = new List<ParentDocument>(count);
        for (var i = 0; i < count; i++) {
            ct.ThrowIfCancellationRequested();
            docs.Add(new ParentDocument {
                ChunkId = ChunkId.From(ReadString(br)),
                FilePath = ReadString(br),
                SymbolFqn = ReadString(br),
                StartLine = br.ReadInt32(),
                EndLine = br.ReadInt32(),
                SourceText = ReadString(br),
                IsTruncated = br.ReadBoolean()
            });
        }
        AddRange(docs);
        return true;
    }

    /// <summary>
    /// 检查 IKvStore 中是否存在父文档持久化数据。
    /// </summary>
    public async Task<bool> ExistsAsync(string dirPath, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(dirPath);
        using var lease = await _factory.AcquireAsync().ConfigureAwait(false);
        var bytes = await lease.GetAsync(KeyParentDocs, ct).ConfigureAwait(false);
        return bytes is not null;
    }

    private static void WriteString(BinaryWriter bw, string s) {
        var bytes = System.Text.Encoding.UTF8.GetBytes(s);
        bw.Write(bytes.Length);
        bw.Write(bytes);
    }

    private static string ReadString(BinaryReader br) {
        var len = br.ReadInt32();
        return System.Text.Encoding.UTF8.GetString(br.ReadBytes(len));
    }

    /// <summary>释放资源（无锁实现，空操作）。</summary>
    public void Dispose() {
        Interlocked.Exchange(ref _disposed, 1);
    }
}
