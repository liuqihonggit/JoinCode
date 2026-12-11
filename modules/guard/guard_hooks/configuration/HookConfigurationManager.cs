
namespace Core.Hooks.Configuration;

/// <summary>
/// 钩子配置管理器接口
/// </summary>
public interface IHookConfigurationManager {
    /// <summary>
    /// 加载所有钩子配置
    /// </summary>
    Task<HookConfigurationGroup> LoadAllHooksAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取特定事件的钩子
    /// </summary>
    Task<IReadOnlyList<SourcedHookConfig>> GetHooksForEventAsync(
        HookEvent hookEvent,
        string? matcher = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取排序后的匹配器
    /// </summary>
    Task<IReadOnlyList<string>> GetSortedMatchersAsync(
        HookEvent hookEvent,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 添加钩子配置
    /// </summary>
    Task AddHookAsync(
        HookSource source,
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 移除钩子配置
    /// </summary>
    Task RemoveHookAsync(
        HookSource source,
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 清除缓存
    /// </summary>
    Task InvalidateCacheAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 钩子配置管理器实现
/// </summary>
public sealed partial record HookConfigurationManager : IHookConfigurationManager, IAsyncDisposable {
    private readonly IFileSystem _fs;
    private readonly ILogger<HookConfigurationManager>? _logger;
    private volatile ImmutableHamT<HookSource, IHookConfigurationProvider> _providers = ImmutableHamT<HookSource, IHookConfigurationProvider>.Empty;
    private volatile ImmutableHamT<string, HookConfigurationGroup> _cache = ImmutableHamT<string, HookConfigurationGroup>.Empty;

    private const string CacheKey = "all_hooks";
    private Task _mutationTail = Task.CompletedTask;
    private Task<HookConfigurationGroup>? _loadTask;
    private long _cacheVersion;
    private int _disposed;

    /// <summary>
    /// 构造函数 — 注入文件系统与可选的日志记录器
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">可选的日志记录器</param>
    public HookConfigurationManager(
        IFileSystem fs,
        ILogger<HookConfigurationManager>? logger = null) {

        _fs = fs;
        _logger = logger;
    }

    /// <summary>
    /// 注册配置提供者
    /// </summary>
    public void RegisterProvider(HookSource source, IHookConfigurationProvider provider) {
        var current = _providers;
        while (true) {
            var updated = current.SetItem(source, provider);
            if (Interlocked.CompareExchange(ref _providers, updated, current) == current) break;
            current = _providers;
        }
        _logger?.LogDebug("Registered hook configuration provider for source: {Source}", source);
    }

    /// <inheritdoc />
    public async Task<HookConfigurationGroup> LoadAllHooksAsync(CancellationToken cancellationToken = default) {
        // 检查缓存
        if (_cache.TryGetValue(CacheKey, out var cached)) {
            return cached;
        }

        // 单飞加载：并发调用共享同一个加载任务，加载期间发生写入则丢弃本次结果（由写入方失效缓存）
        while (true) {
            var existing = Volatile.Read(ref _loadTask);
            if (existing is not null) {
                return await existing.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            var tcs = new TaskCompletionSource<HookConfigurationGroup>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (Interlocked.CompareExchange(ref _loadTask, tcs.Task, null) != null)
                continue;

            try {
                var version = Interlocked.Read(ref _cacheVersion);
                var group = await LoadAllHooksCoreAsync(CancellationToken.None).ConfigureAwait(false);
                if (Interlocked.Read(ref _cacheVersion) == version) {
                    while (true) {
                        var current = _cache;
                        var updated = current.SetItem(CacheKey, group);
                        if (Interlocked.CompareExchange(ref _cache, updated, current) == current) break;
                    }
                }
                tcs.TrySetResult(group);
                return group;
            } catch (Exception ex) {
                tcs.TrySetException(ex);
                throw;
            } finally {
                _ = Interlocked.CompareExchange(ref _loadTask, null, tcs.Task);
            }
        }
    }

    private async Task<HookConfigurationGroup> LoadAllHooksCoreAsync(CancellationToken cancellationToken) {
        var group = new HookConfigurationGroup();

        // 按优先级顺序加载各来源
        var sources = Enum.GetValues<HookSource>()
            .OrderBy(s => s.GetPriority());

        foreach (var source in sources) {
            if (_providers.TryGetValue(source, out var provider)) {
                try {
                    var hooks = await provider.LoadHooksAsync(cancellationToken).ConfigureAwait(false);
                    foreach (var hook in hooks) {
                        group.Add(hook);
                    }

                    _logger?.LogDebug(
                        "Loaded {Count} hooks from {Source}",
                        hooks.Count,
                        source);
                } catch (Exception ex) {
                    _logger?.LogError(
                        ex,
                        "Failed to load hooks from {Source}",
                        source);
                }
            }
        }

        return group;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SourcedHookConfig>> GetHooksForEventAsync(
        HookEvent hookEvent,
        string? matcher = null,
        CancellationToken cancellationToken = default) {
        var group = await LoadAllHooksAsync(cancellationToken).ConfigureAwait(false);
        return group.GetHooks(hookEvent, matcher);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetSortedMatchersAsync(
        HookEvent hookEvent,
        CancellationToken cancellationToken = default) {
        var group = await LoadAllHooksAsync(cancellationToken).ConfigureAwait(false);
        return group.GetSortedMatchers(hookEvent);
    }

    /// <inheritdoc />
    public async Task AddHookAsync(
        HookSource source,
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default) {
        if (!_providers.TryGetValue(source, out var provider)) {
            throw new InvalidOperationException($"No provider registered for source: {source}");
        }

        if (!source.IsEditable()) {
            throw new InvalidOperationException($"Source {source} is not editable");
        }

        await RunSerializedMutationAsync(async () => {
            Interlocked.Increment(ref _cacheVersion);
            await provider.AddHookAsync(hookEvent, matcher, hook, cancellationToken).ConfigureAwait(false);
            ClearCache();
        }, cancellationToken).ConfigureAwait(false);

        _logger?.LogInformation(
            "Added hook to {Source} for event {Event}: {HookDisplay}",
            source,
            hookEvent,
            hook.GetDisplayText());

    }

    /// <inheritdoc />
    public async Task RemoveHookAsync(
        HookSource source,
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default) {
        if (!_providers.TryGetValue(source, out var provider)) {
            throw new InvalidOperationException($"No provider registered for source: {source}");
        }

        if (!source.IsEditable()) {
            throw new InvalidOperationException($"Source {source} is not editable");
        }

        await RunSerializedMutationAsync(async () => {
            Interlocked.Increment(ref _cacheVersion);
            await provider.RemoveHookAsync(hookEvent, matcher, hook, cancellationToken).ConfigureAwait(false);
            ClearCache();
        }, cancellationToken).ConfigureAwait(false);

        _logger?.LogInformation(
            "Removed hook from {Source} for event {Event}: {HookDisplay}",
            source,
            hookEvent,
            hook.GetDisplayText());

    }

    /// <inheritdoc />
    public Task InvalidateCacheAsync(CancellationToken cancellationToken = default) {
        Interlocked.Increment(ref _cacheVersion);
        ClearCache();
        _logger?.LogDebug("Hook configuration cache invalidated");
        return Task.CompletedTask;
    }

    /// <summary>串行化写操作 — 单写者任务链，后序写等待前序完成，无需锁</summary>
    private async Task RunSerializedMutationAsync(Func<Task> mutation, CancellationToken cancellationToken) {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = Interlocked.Exchange(ref _mutationTail, completion.Task);
        try {
            try { await previous.ConfigureAwait(false); } catch (Exception ex) {
                _logger?.LogDebug(ex, "前序钩子配置写操作失败,继续当前写操作");
            }
            cancellationToken.ThrowIfCancellationRequested();
            await mutation().ConfigureAwait(false);
            completion.SetResult();
        } catch (Exception ex) {
            completion.SetException(ex);
            throw;
        }
    }

    private void ClearCache() {
        while (true) {
            var current = _cache;
            if (Interlocked.CompareExchange(ref _cache, ImmutableHamT<string, HookConfigurationGroup>.Empty, current) == current) break;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { await _mutationTail.ConfigureAwait(false); } catch (Exception ex) {
            _logger?.LogDebug(ex, "等待钩子配置写操作完成时出错");
        }
        var loadTask = Volatile.Read(ref _loadTask);
        if (loadTask is not null) {
            try { await loadTask.ConfigureAwait(false); } catch (Exception ex) {
                _logger?.LogDebug(ex, "等待钩子配置加载任务完成时出错");
            }
        }
    }
}

/// <summary>
/// 钩子配置提供者接口
/// </summary>
public interface IHookConfigurationProvider {
    /// <summary>
    /// 加载钩子配置
    /// </summary>
    Task<List<SourcedHookConfig>> LoadHooksAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 添加钩子
    /// </summary>
    Task AddHookAsync(
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 移除钩子
    /// </summary>
    Task RemoveHookAsync(
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// JSON 文件配置提供者
/// </summary>
public partial class JsonFileHookConfigurationProvider : IHookConfigurationProvider {
    /// <summary>
    /// <see cref="HookCommand"/> 的多态判别属性名（唯一来源是 <c>HookCommand</c> 上的
    /// <c>JsonPolymorphic(TypeDiscriminatorPropertyName = ...)</c>；此处显式持有是为了能在反序列化前做键重写，
    /// 由单测断言与特性一致，避免两处漂移）。
    /// </summary>
    internal const string DiscriminatorProperty = "$hook_type";

    private readonly string _filePath;
    private readonly HookSource _source;
    private readonly IFileSystem _fs;
    private readonly ILogger? _logger;

    /// <summary>
    /// 构造函数 — 注入文件路径、配置来源、文件系统与可选的日志记录器
    /// </summary>
    /// <param name="filePath">钩子配置 JSON 文件路径</param>
    /// <param name="source">配置来源标识</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">可选的日志记录器</param>
    public JsonFileHookConfigurationProvider(
        string filePath,
        HookSource source,
        IFileSystem fs,
        ILogger? logger = null) {
        _filePath = filePath;
        _source = source;
        _fs = fs;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<List<SourcedHookConfig>> LoadHooksAsync(CancellationToken cancellationToken = default) {
        var hooks = new List<SourcedHookConfig>();

        if (!_fs.FileExists(_filePath)) {
            return hooks;
        }

        try {
            var text = await _fs.ReadAllText(_filePath).ConfigureAwait(false);
            var json = ConfigTextFormat.ToJson(_filePath, text);
            var normalized = NormalizeHookTypeDiscriminator(json);
            var settings = RelaxedJsonSerializer.Deserialize(normalized, HooksJsonContext.Default.HookSettingsFile);

            if (settings?.Hooks == null) {
                return hooks;
            }

            var declaredCount = settings.Hooks.Sum(e => e.Value.Sum(m => m.Hooks.Count));

            foreach (var eventEntry in settings.Hooks) {
                var hookEvent = HookEventExtensions.FromValue(eventEntry.Key);
                if (hookEvent is null) {
                    _logger?.LogWarning("Unknown hook event: {Event}", eventEntry.Key);
                    continue;
                }

                foreach (var matcher in eventEntry.Value) {
                    foreach (var command in matcher.Hooks) {
                        hooks.Add(new SourcedHookConfig {
                            Event = hookEvent.Value,
                            Matcher = matcher.Matcher,
                            Command = command,
                            Source = _source
                        });
                    }
                }
            }

            // 静默 0 条是最难查的失败形态（本轮真机踩过：判别名写成基准的 "type" → 整份配置解析成 0 条，
            // CLI 侧毫无提示）。这里在「声明了 hooks 却一条也解析不出来」时明确告警。
            if (declaredCount > 0 && hooks.Count == 0) {
                _logger?.LogWarning(
                    "Hook 配置 {FilePath} 声明了 {Count} 条 hook，但一条也没解析成功 —— 检查 hookSpecificOutput/type 判别字段与事件名",
                    _filePath,
                    declaredCount);
            }
        } catch (Exception ex) {
            _logger?.LogError(ex, "Failed to load hooks from {FilePath}", _filePath);
        }

        return hooks;
    }

    /// <summary>
    /// 兼容基准的 <c>"type": "command"</c> 写法（TASK130-A9）。
    /// <para>
    /// 本仓 <see cref="HookCommand"/> 的多态判别名是 <c>$hook_type</c>，而基准/官方文档写 <c>type</c>。
    /// 按官方格式写的配置会解析成 0 条且无任何提示 —— 这里在反序列化前把 <c>type</c> 重命名为
    /// <c>$hook_type</c>（已有 <c>$hook_type</c> 时不动），两种写法都能生效。
    /// </para>
    /// </summary>
    internal static string NormalizeHookTypeDiscriminator(string json) {
        if (!json.Contains("\"type\"", StringComparison.Ordinal)) {
            return json;
        }

        try {
            if (JsonNode.Parse(json) is not JsonObject root || root["hooks"] is not JsonObject events) {
                return json;
            }

            var changed = false;
            foreach (var eventEntry in events) {
                if (eventEntry.Value is not JsonArray matchers) continue;

                foreach (var matcher in matchers) {
                    if (matcher is not JsonObject matcherObject || matcherObject["hooks"] is not JsonArray hookList) continue;

                    for (var index = 0; index < hookList.Count; index++) {
                        if (hookList[index] is not JsonObject hookObject) continue;
                        if (hookObject.ContainsKey(DiscriminatorProperty) || hookObject["type"] is not JsonValue typeValue) continue;
                        if (!typeValue.TryGetValue<string>(out var typeText)) continue;

                        // System.Text.Json 要求多态判别名必须是对象的**第一个**属性（追加到末尾会抛），
                        // 所以这里重建对象：先写判别名，再按原顺序搬其余字段。
                        var rebuilt = new JsonObject { [DiscriminatorProperty] = JsonValue.Create(typeText) };
                        foreach (var property in hookObject) {
                            if (property.Key is "type") continue;
                            rebuilt[property.Key] = property.Value?.DeepClone();
                        }

                        hookList[index] = rebuilt;
                        changed = true;
                    }
                }
            }

            return changed ? root.ToJsonString() : json;
        } catch (JsonException) {
            // 非法 JSON 交回原解析路径，由它的错误日志报出来。
            return json;
        }
    }

    /// <inheritdoc />
    public async Task AddHookAsync(
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default) {
        var directory = Path.GetDirectoryName(_filePath);
        DirectoryHelper.EnsureDirectoryExists(_fs, directory);

        await EditHooksFileAsync(settings => {
            var eventKey = hookEvent.ToEventName();
            if (!settings.Hooks.TryGetValue(eventKey, out var matchers)) {
                matchers = new List<HookMatcher>();
                settings.Hooks[eventKey] = matchers;
            }

            var existingMatcher = matchers.FirstOrDefault(m => m.Matcher == matcher);
            if (existingMatcher == null) {
                existingMatcher = new HookMatcher {
                    Matcher = matcher,
                    Hooks = new List<HookCommand>()
                };
                matchers.Add(existingMatcher);
            }

            existingMatcher.Hooks.Add(hook);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RemoveHookAsync(
        HookEvent hookEvent,
        string? matcher,
        HookCommand hook,
        CancellationToken cancellationToken = default) {
        var directory = Path.GetDirectoryName(_filePath);
        DirectoryHelper.EnsureDirectoryExists(_fs, directory);

        await EditHooksFileAsync(settings => {
            var eventKey = hookEvent.ToEventName();
            if (!settings.Hooks.TryGetValue(eventKey, out var matchers)) {
                return;
            }

            var existingMatcher = matchers.FirstOrDefault(m => m.Matcher == matcher);
            if (existingMatcher == null) {
                return;
            }

            existingMatcher.Hooks.RemoveAll(h => h.IsEqualTo(hook));

            if (existingMatcher.Hooks.Count == 0) {
                matchers.Remove(existingMatcher);
            }

            if (matchers.Count == 0) {
                settings.Hooks.Remove(eventKey);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 原子编辑钩子配置文件 — per-file AsyncLock 串行执行 read→transform→write，消除并发竞态
    /// </summary>
    private async Task EditHooksFileAsync(Action<HookSettingsFile> transform, CancellationToken cancellationToken) {
        try {
            await _fs.EditFileAsync<bool>(_filePath, async (bytes, ct) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                var json = ConfigTextFormat.ToJson(_filePath, content);
                var root = JsonNode.Parse(json) as JsonObject ?? new JsonObject();
                var normalized = NormalizeHookTypeDiscriminator(json);
                var settings = RelaxedJsonSerializer.Deserialize(normalized, HooksJsonContext.Default.HookSettingsFile);
                if (settings?.Hooks is null) {
                    settings = new HookSettingsFile { Hooks = new Dictionary<string, List<HookMatcher>>() };
                }
                transform(settings);

                // 只替换 hooks 子树，保留 settings.yml 其余顶层配置（vendor/current/statusline 等）
                var merged = new HookSettingsFile { Hooks = settings.Hooks };
                var hooksJson = RelaxedJsonSerializer.Serialize(merged, HooksJsonContext.Default);
                root["hooks"] = JsonNode.Parse(hooksJson)?["hooks"]?.DeepClone();

                var output = ConfigTextFormat.FromJson(_filePath, root.ToJsonString());
                var newBytes = FileEncodingDetector.EncodeString(output, encoding);
                return new EditFileTransformResult<bool>(newBytes, true);
            }, cancellationToken).ConfigureAwait(false);
        } catch (FileNotFoundException) {
            var settings = new HookSettingsFile { Hooks = new Dictionary<string, List<HookMatcher>>() };
            transform(settings);
            var json = RelaxedJsonSerializer.Serialize(settings, HooksJsonContext.Default);
            var output = ConfigTextFormat.FromJson(_filePath, json);
            await _fs.WriteAllTextAsync(_filePath, output, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// 钩子设置文件结构
/// </summary>
public partial class HookSettingsFile {
    /// <summary>
    /// 钩子配置表 — 键为事件名称,值为该事件下的匹配器列表
    /// </summary>
    public Dictionary<string, List<HookMatcher>> Hooks { get; init; } = new();
}