namespace State;


/// <summary>
/// 共享的 Transcript 文件写入器 — 提取自 TranscriptService 和 AgentTranscriptService
/// 封装 JSONL 格式的纯追加写入(O(1))和逐行流式读取,消除两个服务间的重复代码 — ADR 0144
/// 读取兼容回退存量 .json(JSON 数组);并发保护:Actor 邮箱管道串行化写操作,消除显式锁 — TASK001
/// </summary>
internal sealed class TranscriptFileWriter : IAsyncDisposable {
    private readonly TranscriptFileWriterActor _actor;
    private readonly string _sessionsDirectory;
    private readonly ILogger? _logger;
    private readonly IFileSystem _fs;
    private readonly IPasteStore? _pasteStore;
    private int _disposed;

    private static readonly int MaxPastedContentLength = FeatureFlagCatalog.GetInt("TranscriptFileWriter.MaxPastedContentLength"); // yaml默认 1024

    private bool? _isFileSystemRestricted;

    /// <summary>构造 Transcript 文件写入器。</summary>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="sessionsDirectory">会话目录。</param>
    /// <param name="logger">可选的日志记录器。</param>
    /// <param name="pasteStore">可选的粘贴存储。</param>
    public TranscriptFileWriter(IFileSystem fs, string sessionsDirectory, ILogger? logger = null, IPasteStore? pasteStore = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _sessionsDirectory = sessionsDirectory;
        _logger = logger;
        _pasteStore = pasteStore;
        _actor = new TranscriptFileWriterActor(this, logger);
    }

    private bool IsFileSystemRestricted {
        get {
            if (_isFileSystemRestricted.HasValue) return _isFileSystemRestricted.Value;

            try {
                var probePath = Path.Combine(_sessionsDirectory, $".probe_{Guid.NewGuid():N}");
                _fs.WriteAllText(probePath, "p").GetAwaiter().GetResult();  // style-allow: sync-block — 同步探针契约: 转录可用性探针同步写入
                if (_fs.FileExists(probePath)) _fs.DeleteFile(probePath);
                _isFileSystemRestricted = false;
            } catch {
                _isFileSystemRestricted = true;
                _logger?.LogInformation("[Transcript] 检测到文件系统受限（沙箱环境），会话记录写入将被跳过");
            }

            return _isFileSystemRestricted.Value;
        }
    }

    /// <summary>
    /// 追加单条记录到 JSONL 文件(纯追加,O(1) — ADR 0144)
    /// </summary>
    public async Task AppendEntryAsync(string filePath, TranscriptEntry entry, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(entry);

        var reply = TcsFactory.Create<Unit>();
        _actor.Tell(new AppendEntryCmd(filePath, entry, reply));
        await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task AppendEntryInternalAsync(string filePath, TranscriptEntry entry, CancellationToken cancellationToken) {
        var entryToWrite = await MaybeOffloadToPasteStore(entry).ConfigureAwait(false);
        try {
            EnsureDirectoryExists(Path.GetDirectoryName(filePath));
            var line = RelaxedJsonSerializer.Serialize(entryToWrite, TranscriptJsonlContext.Default);
            await _fs.AppendAllTextAsync(filePath, line + '\n', cancellationToken).ConfigureAwait(false);
        } catch (UnauthorizedAccessException) {
            LogRestrictedWarning("[Transcript:WRITE:71]", filePath);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogError("[Transcript:WRITE:75] 追加单条记录失败: {FilePath} | {Message}", filePath, ex.Message);
        }
    }

    /// <summary>
    /// 追加多条记录到 JSONL 文件(纯追加,批量拼行单次 IO — ADR 0144)
    /// </summary>
    public async Task AppendEntriesAsync(string filePath, IReadOnlyList<TranscriptEntry> entries, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0) return;

        _logger?.LogDebug("AppendEntriesAsync: filePath={FilePath}, count={Count}", filePath, entries.Count);

        var reply = TcsFactory.Create<Unit>();
        _actor.Tell(new AppendEntriesCmd(filePath, entries, reply));
        await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task AppendEntriesInternalAsync(string filePath, IReadOnlyList<TranscriptEntry> entries, CancellationToken cancellationToken) {
        try {
            EnsureDirectoryExists(Path.GetDirectoryName(filePath));
            var builder = new StringBuilder();
            foreach (var entry in entries) {
                var entryToWrite = await MaybeOffloadToPasteStore(entry).ConfigureAwait(false);
                builder.Append(RelaxedJsonSerializer.Serialize(entryToWrite, TranscriptJsonlContext.Default)).Append('\n');
            }

            await _fs.AppendAllTextAsync(filePath, builder.ToString(), cancellationToken).ConfigureAwait(false);
            _logger?.LogDebug("{Count} transcript entries appended to {FilePath}", entries.Count, filePath);
        } catch (UnauthorizedAccessException) {
            LogRestrictedWarning("[Transcript:WRITE:108]", filePath);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogError("[Transcript:WRITE:112] 追加多条记录失败: {FilePath} | {Message}", filePath, ex.Message);
        }
    }

    /// <summary>
    /// 从转录文件加载所有记录 — .jsonl 逐行流式解析(行级容错+paste-cache 还原,ADR 0144)；
    /// .jsonl 不存在时回退存量 .json(JSON 数组整体解析)。
    /// </summary>
    public async Task<IReadOnlyList<TranscriptEntry>> LoadTranscriptAsync(string filePath, CancellationToken cancellationToken = default) {
        var readablePath = ResolveReadablePath(filePath);
        if (readablePath is null) {
            return Array.Empty<TranscriptEntry>();
        }

        try {
            return IsJsonlPath(readablePath)
                ? await ReadJsonlLinesAsync(readablePath, cancellationToken).ConfigureAwait(false)
                : await ReadJsonAsync(readablePath, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogError(ex, "Failed to load transcript from {FilePath}", readablePath);
            return Array.Empty<TranscriptEntry>();
        }
    }

    /// <summary>可读路径解析 — .jsonl 优先；不存在时回退同目录 .json(存量数组格式)；都不存在返回 null。</summary>
    private string? ResolveReadablePath(string filePath) {
        if (_fs.FileExists(filePath)) return filePath;
        var legacyPath = ToLegacyJsonPath(filePath);
        return _fs.FileExists(legacyPath) ? legacyPath : null;
    }

    /// <summary>.jsonl 路径 → 同目录 .json 存量路径；非 .jsonl 路径返回原值。</summary>
    private static string ToLegacyJsonPath(string filePath) =>
        filePath.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? filePath[..^6] + ".json" : filePath;

    /// <summary>是否 JSONL 路径(扩展名判定 — 追加路径与回退路径的分派依据)。</summary>
    private static bool IsJsonlPath(string filePath) =>
        filePath.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase);

    /// <summary>逐行流式解析 JSONL — 行级容错(坏行跳过) + 逐条 paste-cache 还原。</summary>
    private async Task<List<TranscriptEntry>> ReadJsonlLinesAsync(string filePath, CancellationToken cancellationToken) {
        var json = await ReadAllTextWithWriteShareAsync(filePath, cancellationToken).ConfigureAwait(false);
        var result = new List<TranscriptEntry>();
        if (json.Length == 0) return result;

        foreach (var line in json.Split('\n')) {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try {
                var entry = RelaxedJsonSerializer.Deserialize(line, TranscriptJsonContext.Default.TranscriptEntry);
                if (entry is not null) {
                    result.Add(await ResolveFromPasteStore(entry).ConfigureAwait(false));
                }
            } catch (JsonException ex) {
                _logger?.LogWarning(ex, "Skipping malformed line in transcript {FilePath}", filePath);
            }
        }

        return result;
    }

    /// <summary>读 JSON 数组文件为 List(存量 .json 回退读取 — 不存在返回空列表)。</summary>
    private async Task<List<TranscriptEntry>> ReadJsonAsync(string filePath, CancellationToken cancellationToken) {
        if (!_fs.FileExists(filePath)) return new List<TranscriptEntry>();

        var json = await ReadAllTextWithWriteShareAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json)) return new List<TranscriptEntry>();

        var entries = RelaxedJsonSerializer.Deserialize(json, TranscriptJsonContext.Default.ListTranscriptEntry);
        if (entries is null) return new List<TranscriptEntry>();

        var result = new List<TranscriptEntry>(entries.Count);
        foreach (var e in entries) {
            result.Add(await ResolveFromPasteStore(e).ConfigureAwait(false));
        }
        return result;
    }

    /// <summary>写空转录文件（仅当文件不存在时）— 会话实体先于首条消息诞生;JSONL 空文件即 0 字节文件(ADR 0144)。</summary>
    public async Task WriteEmptyTranscriptAsync(string filePath, CancellationToken cancellationToken = default) {
        if (_fs.FileExists(filePath)) return;
        EnsureDirectoryExists(Path.GetDirectoryName(filePath));
        await _fs.WriteAllTextAsync(filePath, string.Empty, cancellationToken).ConfigureAwait(false);
    }
    /// <summary>
    /// 验证 ID 只包含合法字符
    /// </summary>
    public static void ValidateId(string id, string paramName) {
        foreach (var c in id) {
            if (!char.IsLetterOrDigit(c) && c != '-' && c != '_') {
                throw new ArgumentException($"ID contains invalid character: '{c}'", paramName);
            }
        }
    }

    private void EnsureDirectoryExists(string? directory) {
        if (!string.IsNullOrEmpty(directory)) {
            DirectoryHelper.EnsureDirectoryExists(_fs, directory);
        }
    }

    /// <summary>
    /// 用 FileShare.ReadWrite 读取所有文本 — 允许并发写入者,避免 ReadAllTextAsync 的 FileShare.Read 阻止写入
    /// </summary>
    private async Task<string> ReadAllTextWithWriteShareAsync(string filePath, CancellationToken cancellationToken) {
        try {
            return await _fs.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
        } catch (UnauthorizedAccessException) {
            try {
                await using var stream = _fs.CreateStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            } catch (FileNotFoundException) {
                return string.Empty;
            }
        }
    }

    private async Task EnsureFileExists(string filePath) {
        if (!_fs.FileExists(filePath)) {
            try {
                await _fs.CreateStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite).DisposeAsync().ConfigureAwait(false);
            } catch (IOException ex) when (_fs.FileExists(filePath)) {
                _logger?.LogDebug(ex, "Transcript file already exists (created by another process): {FilePath}", filePath);
            } catch (UnauthorizedAccessException) {
                LogRestrictedWarning("[Transcript:CREATE:223]", filePath);
            }
        }
    }

    /// <summary>异步释放资源。</summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _actor.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Transcript 文件写入 Actor — 串行化写操作，消除显式锁 — TASK001
    /// </summary>
    private sealed class TranscriptFileWriterActor : ActorBase<TranscriptFileWriterCommand, Unit> {
        private readonly TranscriptFileWriter _owner;
        private readonly ILogger? _logger;

        /// <summary>构造 Transcript 文件写入 Actor。</summary>
        /// <param name="owner">所属的文件写入器。</param>
        /// <param name="logger">可选的日志记录器。</param>
        public TranscriptFileWriterActor(TranscriptFileWriter owner, ILogger? logger) : base() {
            _owner = owner;
            _logger = logger;
        }

        /// <summary>Ask 模式等待回复 — 暴露 protected AskAwait 供外部调用。</summary>
        public async Task<T> AskReplyAsync<T>(TaskCompletionSource<T> tcs, CancellationToken ct = default)
            => await base.AskAwait(tcs, ct).ConfigureAwait(false);

        protected override void Handle(TranscriptFileWriterCommand cmd, CancellationToken ct) { RegisterInFlight(HandleAsyncImpl(cmd, ct).AsTask()); }

        private async ValueTask HandleAsyncImpl(TranscriptFileWriterCommand cmd, CancellationToken ct) {
            switch (cmd) {
                case AppendEntryCmd(var filePath, var entry, var reply):
                await _owner.AppendEntryInternalAsync(filePath, entry, ct).ConfigureAwait(false);
                reply.SetResult(Unit.Value);
                break;
                case AppendEntriesCmd(var filePath, var entries, var reply):
                await _owner.AppendEntriesInternalAsync(filePath, entries, ct).ConfigureAwait(false);
                reply.SetResult(Unit.Value);
                break;
            }
        }

        protected override void OnConsumerError(Exception ex)
            => _logger?.LogWarning(ex, "TranscriptFileWriterActor 命令处理异常");
    }

    private void LogRestrictedWarning(string marker, string filePath) {
        if (IsFileSystemRestricted) {
            _logger?.LogDebug("{Marker} 沙箱环境, 跳过: {FilePath}", marker, filePath);
        } else {
            _logger?.LogWarning("{Marker} 文件权限不足或沙箱拦截: {FilePath}", marker, filePath);
        }
    }

    /// <summary>
    /// 序列化前：大文本(>1024字符)存到 paste-cache，Content 置空，设 ContentHash — 对齐 TS addToPromptHistory
    /// </summary>
    private async Task<TranscriptEntry> MaybeOffloadToPasteStore(TranscriptEntry entry) {
        if (_pasteStore is null || string.IsNullOrEmpty(entry.Content) || entry.Content.Length <= MaxPastedContentLength) {
            return entry;
        }

        try {
            var hash = _pasteStore.HashPastedText(entry.Content);
            await _pasteStore.StorePastedText(hash, entry.Content).ConfigureAwait(false);
            return entry with { Content = string.Empty, ContentHash = hash };
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "粘贴内容卸载到 paste-cache 失败，将内联存储");
            return entry;
        }
    }

    /// <summary>
    /// 反序列化后：如果有 ContentHash 引用，从 paste-cache 还原 Content — 对齐 TS resolveStoredPastedContent
    /// </summary>
    private async Task<TranscriptEntry> ResolveFromPasteStore(TranscriptEntry entry) {
        if (_pasteStore is null || string.IsNullOrEmpty(entry.ContentHash)) {
            return entry;
        }

        try {
            var content = await _pasteStore.RetrievePastedText(entry.ContentHash).ConfigureAwait(false);
            if (content is not null) {
                return entry with { Content = content, ContentHash = null };
            }
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "从 paste-cache 还原内容失败: {Hash}", entry.ContentHash);
        }

        return entry;
    }
}