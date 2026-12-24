namespace Core.Memdir;

/// <summary>
/// 思考记录存储实现 — 按会话 ID 维护思考条目列表,支持加载、保存、查询最近/最新条目与清空操作。
/// </summary>
public sealed partial class ThinkingStore : ServiceEntity, IThinkingStore, IDisposable {
    private ImmutableHamT<SessionId, ImmutableList<ThinkingEntry>> _entries = ImmutableHamT<SessionId, ImmutableList<ThinkingEntry>>.Empty;
    private readonly string _storagePath;
    private readonly IFileOperationService _fileOperationService;
    private readonly IFileSystem _fs;
    private readonly ILogger<ThinkingStore>? _logger;
    private readonly IClockService _clock;
    private readonly ThinkingStoreActor _actor;
    private readonly Lazy<Task> _loadTask;
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;

    /// <summary>
    /// 构造函数 — 注入存储路径选项、文件操作服务、文件系统、日志与时钟等依赖。
    /// </summary>
    public ThinkingStore(IOptions<MemdirOptions> options, IFileOperationService fileOperationService, IFileSystem fs, ILogger<ThinkingStore>? logger = null, IClockService? clock = null) {
        _storagePath = options?.Value?.StoragePath ?? throw new ArgumentNullException(nameof(options));
        _fileOperationService = fileOperationService ?? throw new ArgumentNullException(nameof(fileOperationService));
        _fs = fs;
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
        _actor = new ThinkingStoreActor(this, logger);
        _loadTask = new Lazy<Task>(
            () => LoadAsync(CancellationToken.None),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public Task InitializeAsync(CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        return _loadTask.Value.WaitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task StoreAsync(SessionId sessionId, string content, string? modelId, CancellationToken cancellationToken = default) {
        if (sessionId.IsEmpty) throw new ArgumentNullException(nameof(sessionId));
        if (string.IsNullOrEmpty(content)) return;

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var entry = new ThinkingEntry {
            SessionId = sessionId,
            Content = content,
            ModelId = modelId,
            Timestamp = _clock.GetUtcNow()
        };

        ImmutableInterlocked.Update(ref _entries, d => d.SetItem(sessionId, d.GetValueOrDefault(sessionId, ImmutableList<ThinkingEntry>.Empty).Add(entry)));

        _logger?.LogDebug(L.T(StringKey.VaultLogThinkingStore), sessionId, content.Length);

        _ = SaveAsync(_disposeCts.Token).WaitAsync(FeatureFlagCatalog.GetTimeSpan("ThinkingStore.WaitTimeoutMs"), _disposeCts.Token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ThinkingEntry>> GetRecentAsync(SessionId sessionId, int count, CancellationToken cancellationToken = default) {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        if (!Volatile.Read(ref _entries).TryGetValue(sessionId, out var entries)) {
            return [];
        }

        return entries.Skip(Math.Max(0, entries.Count - count)).ToList();
    }

    /// <inheritdoc />
    public async Task<ThinkingEntry?> GetLatestAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        if (!Volatile.Read(ref _entries).TryGetValue(sessionId, out var entries)) {
            return null;
        }

        return entries.Count > 0 ? entries[^1] : null;
    }

    /// <inheritdoc />
    public async Task ClearAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        ImmutableInterlocked.Update(ref _entries, d => d.Remove(sessionId));
        _ = SaveAsync(_disposeCts.Token).WaitAsync(FeatureFlagCatalog.GetTimeSpan("ThinkingStore.WaitTimeout1Ms"), _disposeCts.Token).ConfigureAwait(false);
    }

    private async Task LoadAsync(CancellationToken cancellationToken) {
        var filePath = GetFilePath();
        if (!_fileOperationService.FileExists(filePath)) {
            return;
        }

        try {
            var result = await _fileOperationService.ReadFileAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.Success || string.IsNullOrEmpty(result.Content)) return;
            var json = result.Content;

            var data = RelaxedJsonSerializer.Deserialize(json, ThinkingStoreJsonContext.Default.ThinkingStoreData);
            if (data?.Entries == null) return;

            ImmutableInterlocked.Update(ref _entries, d => {
                foreach (var kvp in data.Entries)
                    d = d.SetItem(global::JoinCode.Abstractions.Ids.SessionId.From(kvp.Key), kvp.Value.ToImmutableList());
                return d;
            });
        } catch (Exception ex) {
            _logger?.LogWarning(ex, L.T(StringKey.VaultLogThinkingLoadFailed));
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken) {
        var key = new IdempotencyKey("thinking-save", Guid.NewGuid().ToString());
        var tcs = TcsFactory.Create<Unit>();
        ThinkingSaveCmd? cmd = null;
        cmd = new ThinkingSaveCmd(key, tcs.SetResult, tcs.SetException,
            ActorBase<ThinkingStoreCommand, Unit>.CreateBackpressureHandler(() => { if (cmd is not null) _actor.TrySend(cmd); }));
        _actor.Tell(cmd);
        await tcs.Task.ConfigureAwait(false);
    }

    private async Task SaveInternalAsync(CancellationToken cancellationToken) {
        try {
            var data = new ThinkingStoreData();
            foreach (var kvp in Volatile.Read(ref _entries)) {
                data.Entries[kvp.Key.Value] = kvp.Value.ToList();
            }

            var filePath = GetFilePath();
            var dir = Path.GetDirectoryName(filePath);
            DirectoryHelper.EnsureDirectoryExists(_fs, dir);

            var json = RelaxedJsonSerializer.Serialize(data, ThinkingStoreJsonContext.Default);
            await _fileOperationService.WriteFileAsync(filePath, json, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) { } catch (Exception ex) {
            _logger?.LogWarning(ex, L.T(StringKey.VaultLogThinkingSaveFailed));
        }
    }

    /// <summary>
    /// 释放取消令牌等同步资源。
    /// </summary>
    public override void Dispose() {
        if (_disposed) return;
        _disposed = true;

        _disposeCts.CancelAndDisposeSafe(_logger);
        base.Dispose();
    }

    /// <summary>异步释放资源 — await Actor 完全退出，禁止 fire-and-forget（JCC9200）</summary>
    public override async ValueTask DisposeAsync() {
        if (_disposed) return;
        _disposed = true;

        _disposeCts.CancelAndDisposeSafe(_logger);
        await _actor.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    private string GetFilePath() => Path.Combine(_storagePath, "thinking_store.json");

    /// <summary>
    /// 思考记录存储 Actor — 串行化文件写操作，消除显式锁 — TASK001
    /// <para>命令通过 Channel 投递，Consumer 单线程串行处理，天然无竞态。</para>
    /// </summary>
    private sealed class ThinkingStoreActor : ActorBase<ThinkingStoreCommand, Unit> {
        private readonly ThinkingStore _owner;
        private readonly ILogger<ThinkingStore>? _logger;

        /// <summary>构造思考记录存储 Actor。</summary>
        /// <param name="owner">所属 ThinkingStore 实例。</param>
        /// <param name="logger">日志记录器。</param>
        public ThinkingStoreActor(ThinkingStore owner, ILogger<ThinkingStore>? logger) : base(idempotencyStore: new IdempotencyStore()) {
            _owner = owner;
            _logger = logger;
        }

        protected override void Handle(ThinkingStoreCommand cmd, CancellationToken ct) { RegisterInFlight(HandleAsyncImpl(cmd, ct).AsTask()); }

        private async ValueTask HandleAsyncImpl(ThinkingStoreCommand cmd, CancellationToken ct) {
            switch (cmd) {
                case ThinkingSaveCmd saveCmd:
                await _owner.SaveInternalAsync(ct).ConfigureAwait(false);
                IdempotencyStore?.TryRegister(saveCmd.IdempotencyKey, Unit.Value);
                saveCmd.OnSuccess(Unit.Value);
                break;
            }
        }

        protected override void OnConsumerError(Exception ex)
            => _logger?.LogWarning(ex, "ThinkingStoreActor 命令处理异常");
    }
}

internal sealed class ThinkingStoreData {
    /// <summary>获取或设置思考记录条目字典（按会话 ID 分组）。</summary>
    public Dictionary<string, List<ThinkingEntry>> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}