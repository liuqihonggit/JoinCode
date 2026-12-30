namespace Core.Context.Compact;

/// <summary>上下文 map 索引 JSON 上下文（DSG084，AOT 兼容）。</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ContextMapNode))]
[JsonSerializable(typeof(ContextMapSessionIndex))]
[JsonSerializable(typeof(ContextMapGlobalIndex))]
internal sealed partial class ContextMapStoreJsonContext : JsonSerializerContext;

/// <summary>
/// 文件系统上下文 map 索引存储（DSG084）—
/// 落盘 <c>{AppData}/notebook/{sessionId}/index.json</c> + 每节点 <c>{nodeId}.json</c>，
/// 并维护 <c>{AppData}/notebook/index.json</c> 全局会话索引（上次会话入口）。
/// </summary>
public sealed partial class FileContextMapIndexStore : ServiceEntity, IContextMapIndexStore {
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<FileContextMapIndexStore>? _logger;
    private readonly string _baseDir;

    /// <summary>初始化文件系统 map 索引存储。</summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="logger">可选日志记录器。</param>
    /// <param name="baseDirectory">可选索引根目录（默认 <c>{AppData}/notebook</c>；测试可显式传入以避免修改全局 AppData）。</param>
    public FileContextMapIndexStore(
        IFileSystem fileSystem,
        ILogger<FileContextMapIndexStore>? logger = null,
        string? baseDirectory = null) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _logger = logger;
        _baseDir = baseDirectory ?? Path.Combine(AppDataConstants.AppDataFolder, "notebook");
    }

    /// <inheritdoc />
    public async Task SaveSessionIndexAsync(
        SessionId sessionId,
        ContextMapNode root,
        IReadOnlyList<ContextMapNode> nodes,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(nodes);
        var dir = SessionDirectory(sessionId);
        _fileSystem.CreateDirectory(dir);

        // 先写全部节点，再写索引，避免索引指向不存在的节点。
        foreach (var node in nodes.Append(root)) {
            if (!IsSafeNodeId(node.NodeId.Value))
                throw new InvalidOperationException($"非法 map 节点 id: {node.NodeId.Value}");
            var nodePath = Path.Combine(dir, node.NodeId.Value + ".json");
            var nodeJson = JsonSerializer.Serialize(node, ContextMapStoreJsonContext.Default.ContextMapNode);
            await _fileSystem.WriteAllTextAsync(nodePath, nodeJson, cancellationToken).ConfigureAwait(false);
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        var existing = await GetSessionIndexAsync(sessionId, cancellationToken).ConfigureAwait(false);
        var index = new ContextMapSessionIndex {
            SessionId = sessionId,
            CreatedAt = existing?.CreatedAt ?? now,
            UpdatedAt = now,
            RootMapId = RootMapId.From(root.NodeId.Value),
            ArchivedCount = root.RangeEnd,
            Nodes = BuildEntries(root, nodes),
        };
        var indexPath = Path.Combine(dir, "index.json");
        var json = JsonSerializer.Serialize(index, ContextMapStoreJsonContext.Default.ContextMapSessionIndex);
        await _fileSystem.WriteAllTextAsync(indexPath, json, cancellationToken).ConfigureAwait(false);

        await UpsertGlobalSessionAsync(new ContextMapSessionEntry {
            SessionId = sessionId,
            Title = sessionId.Value,
            LastActiveAt = now,
            RootMapId = RootMapId.From(root.NodeId.Value),
        }, cancellationToken).ConfigureAwait(false);
        _logger?.LogInformation("[CTX-MAP] index saved session={SessionId} root={RootMapId} nodes={Nodes}",
            sessionId.Value, root.NodeId.Value, nodes.Count);
    }

    /// <inheritdoc />
    public async Task<ContextMapSessionIndex?> GetSessionIndexAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        try {
            var path = Path.Combine(SessionDirectory(sessionId), "index.json");
            if (!_fileSystem.FileExists(path)) return null;
            var json = await _fileSystem.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize(json, ContextMapStoreJsonContext.Default.ContextMapSessionIndex);
        } catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException) {
            _logger?.LogWarning(ex, "[CTX-MAP] 读取会话索引失败 session={SessionId}", sessionId.Value);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<ContextMapNode?> GetNodeAsync(SessionId sessionId, ContextNodeId nodeId, CancellationToken cancellationToken = default) {
        if (!IsSafeNodeId(nodeId.Value)) return null;
        try {
            var path = Path.Combine(SessionDirectory(sessionId), nodeId.Value + ".json");
            if (!_fileSystem.FileExists(path)) return null;
            var json = await _fileSystem.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize(json, ContextMapStoreJsonContext.Default.ContextMapNode);
        } catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException) {
            _logger?.LogWarning(ex, "[CTX-MAP] 读取 map 节点失败 session={SessionId} node={NodeId}", sessionId.Value, nodeId.Value);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ContextMapSessionEntry>> ListSessionsAsync(CancellationToken cancellationToken = default) {
        var index = await ReadGlobalIndexAsync(cancellationToken).ConfigureAwait(false);
        return index.Sessions.OrderByDescending(static s => s.LastActiveAt, StringComparer.Ordinal).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ContextMapNodeEntry>> SearchAsync(
        SessionId sessionId,
        string query,
        int limit,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var index = await GetSessionIndexAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (index is null) return [];
        var max = Math.Max(1, limit);
        var hits = new List<ContextMapNodeEntry>();
        foreach (var entry in index.Nodes) {
            if (hits.Count >= max) break;
            var node = await GetNodeAsync(sessionId, entry.NodeId, cancellationToken).ConfigureAwait(false);
            if (node is null) continue;
            var text = BuildSearchableText(node);
            if (text.Contains(query, StringComparison.OrdinalIgnoreCase)) hits.Add(entry);
        }
        return hits;
    }

    private async Task UpsertGlobalSessionAsync(ContextMapSessionEntry entry, CancellationToken cancellationToken) {
        var index = await ReadGlobalIndexAsync(cancellationToken).ConfigureAwait(false);
        index.Sessions.RemoveAll(s => string.Equals(s.SessionId.Value, entry.SessionId.Value, StringComparison.Ordinal));
        index.Sessions.Add(entry);
        index.Sessions = index.Sessions.OrderByDescending(static s => s.LastActiveAt, StringComparer.Ordinal).ToList();
        _fileSystem.CreateDirectory(_baseDir);
        var json = JsonSerializer.Serialize(index, ContextMapStoreJsonContext.Default.ContextMapGlobalIndex);
        await _fileSystem.WriteAllTextAsync(Path.Combine(_baseDir, "index.json"), json, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ContextMapGlobalIndex> ReadGlobalIndexAsync(CancellationToken cancellationToken) {
        try {
            var path = Path.Combine(_baseDir, "index.json");
            if (!_fileSystem.FileExists(path)) return new ContextMapGlobalIndex();
            var json = await _fileSystem.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize(json, ContextMapStoreJsonContext.Default.ContextMapGlobalIndex)
                ?? new ContextMapGlobalIndex();
        } catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException) {
            _logger?.LogWarning(ex, "[CTX-MAP] 读取全局会话索引失败，按空索引继续");
            return new ContextMapGlobalIndex();
        }
    }

    private static List<ContextMapNodeEntry> BuildEntries(ContextMapNode root, IReadOnlyList<ContextMapNode> nodes) {
        var entries = new List<ContextMapNodeEntry>(nodes.Count + 1) {
            new() {
                NodeId = root.NodeId,
                ParentId = root.ParentId,
                RangeStart = root.RangeStart,
                RangeEnd = root.RangeEnd,
                SummaryPreview = Preview(root.Summary.Brief),
                ChildIds = [.. root.ChildIds],
                Timestamp = root.Timestamp,
            },
        };
        foreach (var node in nodes) {
            entries.Add(new ContextMapNodeEntry {
                NodeId = node.NodeId,
                ParentId = node.ParentId,
                RangeStart = node.RangeStart,
                RangeEnd = node.RangeEnd,
                SummaryPreview = Preview(node.Summary.Brief),
                ChildIds = [.. node.ChildIds],
                Timestamp = node.Timestamp,
            });
        }
        return entries;
    }

    private static string BuildSearchableText(ContextMapNode node) {
        var sb = new StringBuilder();
        Append(sb, node.Summary.Brief);
        Append(sb, node.Summary.KeyFacts);
        Append(sb, node.Summary.FilesAndCommands);
        Append(sb, node.Summary.ErrorsAndFixes);
        Append(sb, node.Summary.OpenQuestions);
        foreach (var msg in node.Messages) Append(sb, msg.Content);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string? text) {
        if (string.IsNullOrWhiteSpace(text)) return;
        sb.AppendLine(text);
    }

    private static string Preview(string? text) {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var normalized = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return normalized.Length > 300 ? normalized[..300] : normalized;
    }

    private string SessionDirectory(SessionId sessionId) =>
        Path.Combine(_baseDir, Sanitize(sessionId.Value));

    private static bool IsSafeNodeId(string? nodeId) =>
        !string.IsNullOrWhiteSpace(nodeId) && nodeId.All(static c => char.IsLetterOrDigit(c) || c is '-' or '_');

    private static string Sanitize(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return "default";
        var chars = value.Trim().Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return new string(chars);
    }
}
