namespace Core.Skills;

/// <summary>
/// 技能服务配置选项
/// </summary>
public sealed record SkillOptions {
    /// <summary>
    /// 技能目录路径
    /// </summary>
    public string SkillsDirectory { get; init; } = AppDataConstants.Paths.SkillsDirectory;
    /// <summary>
    /// 缓存过期时间
    /// </summary>
    public TimeSpan CacheExpiration { get; init; } = FeatureFlagCatalog.GetTimeSpan("SkillService.CacheExpirationMs");

    /// <summary>
    /// 创建默认配置
    /// </summary>
    public SkillOptions() { }

    /// <summary>
    /// 从工作流配置创建技能选项
    /// </summary>
    /// <param name="config">工作流配置；为 null 则使用默认值</param>
    public SkillOptions(WorkflowConfig? config) {
        SkillsDirectory = config is not null && !string.IsNullOrEmpty(config.SkillsDirectory)
            ? config.SkillsDirectory
            : AppDataConstants.Paths.SkillsDirectory;
    }

    /// <summary>
    /// 从工作流配置创建技能选项
    /// </summary>
    /// <param name="config">工作流配置</param>
    /// <returns>技能选项实例</returns>
    public static SkillOptions FromConfig(WorkflowConfig? config) => new(config);
}

/// <summary>
/// 技能服务 — 管理技能注册、查找、执行和重载，集成 MCP 远程技能
/// </summary>
public sealed partial class SkillService : ServiceEntity, ISkillService, IDisposable {
    private readonly SkillOptions _options;
    private readonly IFileOperationService _files;
    private readonly Core.Skills.Mcp.IMcpSkillProvider? _mcpSkillProvider;
    private readonly MiddlewarePipeline<SkillContext> _pipeline;
    private readonly SkillServiceActor _actor;
    private readonly ConcurrentDictionary<string, SkillDefinition> _skills;
    private readonly ConcurrentDictionary<string, SkillLoadIssue> _loadIssues = new(StringComparer.OrdinalIgnoreCase);
    private readonly Core.Skills.Discovery.ISkillDiscoveryService? _discoveryService;
    private readonly ILogger<SkillService>? _logger;
    private DateTime _lastReloadTime = DateTime.MinValue;

    /// <summary>
    /// 创建技能服务
    /// </summary>
    /// <param name="options">技能选项</param>
    /// <param name="files">文件操作服务</param>
    /// <param name="pipeline">中间件管道</param>
    /// <param name="discoveryService">技能发现服务</param>
    /// <param name="mcpSkillProvider">MCP 技能提供者</param>
    /// <param name="logger">日志记录器</param>
    public SkillService(
        SkillOptions options,
        IFileOperationService files,
        MiddlewarePipeline<SkillContext> pipeline,
        Core.Skills.Discovery.ISkillDiscoveryService? discoveryService = null,
        Core.Skills.Mcp.IMcpSkillProvider? mcpSkillProvider = null,
        ILogger<SkillService>? logger = null
        ) {
        Diag.WriteLine("[SKILL-CTOR] 1 assign fields");
        _options = options;
        _files = files;
        _pipeline = pipeline;
        _discoveryService = discoveryService;
        _mcpSkillProvider = mcpSkillProvider;
        _logger = logger;

        _skills = new ConcurrentDictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase);

        Diag.WriteLine("[SKILL-CTOR] 2 LoadBuiltInSkills");
        LoadBuiltInSkills();
        if (JccFeatureFlags.SkillCatalogEnabled) {
            LoadBundledSkills();
            LoadExternalSkillsSync();
        }
        _actor = new SkillServiceActor(this, _logger);
        Diag.WriteLine("[SKILL-CTOR] 3 done");
    }

    /// <summary>
    /// 异步执行指定技能 — 优先查找本地技能，未命中时尝试 MCP 远程技能
    /// </summary>
    /// <param name="skillName">技能名称</param>
    /// <param name="parameters">调用参数</param>
    /// <param name="ctx">执行上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>技能执行结果</returns>
    public async Task<SkillResult> ExecuteAsync(
        string skillName,
        Dictionary<string, JsonElement>? parameters,
        ExecutionContext ctx,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(skillName);

        // 优先查找本地技能
        var skill = await GetSkillAsync(skillName, cancellationToken).ConfigureAwait(false);

        // 本地技能不存在时，尝试 MCP 远程技能 — 对齐 TS executeRemoteSkill
        if (skill == null && _mcpSkillProvider is not null && _mcpSkillProvider.IsSkillAvailable(skillName)) {
            return await ExecuteMcpSkillAsync(skillName, parameters, ctx, cancellationToken).ConfigureAwait(false);
        }

        if (skill == null) {
            return SkillResult.FailureResult(skillName, string.Format(ContractsErrorMessages.SkillNotFound, skillName));
        }

        // 本地技能通过中间件管道执行
        var context = new SkillContext {
            SkillName = skillName,
            Parameters = parameters ?? [],
            Skill = skill,
            ExecutionContext = ctx,
            CancellationToken = cancellationToken
        };

        await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        return context.Result ?? SkillResult.FailureResult(skillName, "Pipeline completed without result");
    }

    /// <summary>
    /// 异步获取所有可用技能 — 合并本地技能和 MCP 远程技能
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>所有可用技能定义列表</returns>
    public async Task<IReadOnlyList<SkillDefinition>> GetAvailableSkillsAsync(CancellationToken cancellationToken = default) {
        var localSkills = _skills.Values;

        // 合并 MCP 远程技能 — 对齐 TS getAllCommands 合并本地+MCP技能
        if (_mcpSkillProvider is not null) {
            var mcpSkills = await _mcpSkillProvider.GetMcpSkillsAsync(cancellationToken).ConfigureAwait(false);
            if (mcpSkills.Count > 0) {
                var combined = new List<SkillDefinition>(_skills.Count + mcpSkills.Count);
                combined.AddRange(localSkills);
                combined.AddRange(mcpSkills);
                return combined;
            }
        }

        return localSkills.ToList();
    }

    /// <summary>
    /// 按名称异步获取技能定义 — 先查本地，未命中再查 MCP 远程技能
    /// </summary>
    /// <param name="skillName">技能名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>技能定义；不存在则返回 null</returns>
    public async Task<SkillDefinition?> GetSkillAsync(string skillName, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrEmpty(skillName);
        var local = _skills.GetValueOrDefault(skillName);
        if (local is not null) return local;

        // 查找 MCP 远程技能
        if (_mcpSkillProvider is not null && _mcpSkillProvider.IsSkillAvailable(skillName)) {
            return await _mcpSkillProvider.TryGetSkillAsync(skillName, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// 判断指定名称的技能是否存在 — 包含本地技能和 MCP 远程技能
    /// </summary>
    /// <param name="skillName">技能名称</param>
    /// <returns>存在返回 true，否则返回 false</returns>
    public bool SkillExists(string skillName) {
        ArgumentException.ThrowIfNullOrEmpty(skillName);
        if (_skills.ContainsKey(skillName)) return true;

        // 检查 MCP 远程技能
        return _mcpSkillProvider is not null && _mcpSkillProvider.IsSkillAvailable(skillName);
    }

    /// <summary>
    /// 异步重载技能 — 指定名称则重载单个技能，否则重载全部
    /// </summary>
    /// <param name="skillName">技能名称；为 null 则重载全部</param>
    /// <param name="ctx">执行上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>重载成功返回 true，否则返回 false</returns>
    public async Task<bool> ReloadAsync(string? skillName, ExecutionContext ctx, CancellationToken cancellationToken = default) {
        var key = new IdempotencyKey("skill-reload", Guid.NewGuid().ToString());
        var tcs = TcsFactory.Create<bool>();
        ReloadCmd? cmd = null;
        cmd = new ReloadCmd(skillName, ctx, key, tcs.SetResult, tcs.SetException,
            ActorBase<ReloadCmd, Unit>.CreateBackpressureHandler(() => { if (cmd is not null) _actor.TrySend(cmd); }));
        _actor.Tell(cmd);
        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// 重载内部实现 — 由 SkillServiceActor Consumer 串行调用，天然无竞态，无需锁
    /// </summary>
    /// <param name="skillName">技能名称；为 null 则重载全部</param>
    /// <param name="ctx">执行上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>重载成功返回 true，否则返回 false</returns>
    private async Task<bool> ReloadInternalAsync(string? skillName, ExecutionContext ctx, CancellationToken cancellationToken) {
        try {
            if (skillName != null) {
                var skill = await LoadSkillFromFileAsync(skillName, ctx).ConfigureAwait(false);
                if (skill != null) {
                    _skills[skillName] = skill;
                    ctx.Logger?.LogInformation(L.T(StringKey.SkillServiceReloaded), skillName);
                    return true;
                }
                return false;
            }

            _skills.Clear();
            _loadIssues.Clear();
            LoadBuiltInSkills();
            if (JccFeatureFlags.SkillCatalogEnabled) {
                LoadBundledSkills();
                LoadExternalSkillsSync();
            } else {
                await LoadExternalSkillsAsync(ctx.CancellationToken).ConfigureAwait(false);
            }
            _lastReloadTime = DateTime.UtcNow;
            ctx.Logger?.LogInformation(L.T(StringKey.SkillServiceReloadAll));
            return true;
        } catch (Exception ex) {
            ctx.Logger?.LogError(ex, L.T(StringKey.SkillServiceReloadFailed));
            return false;
        }
    }

    /// <summary>
    /// 注册技能定义
    /// </summary>
    /// <param name="skill">技能定义</param>
    public void RegisterSkill(SkillDefinition skill) {
        ArgumentNullException.ThrowIfNull(skill);
        _skills[skill.Name] = skill;
    }

    /// <summary>
    /// 注销指定名称的技能
    /// </summary>
    /// <param name="skillName">技能名称</param>
    /// <returns>注销成功返回 true，否则返回 false</returns>
    public bool UnregisterSkill(string skillName) {
        ArgumentException.ThrowIfNullOrEmpty(skillName);
        return _skills.TryRemove(skillName, out _);
    }

    /// <summary>获取技能文件加载失败记录 — /skills 据此把无效技能原因置顶展示（报错先浮顶）。</summary>
    public IReadOnlyList<SkillLoadIssue> GetLoadIssues()
        => _loadIssues.Values.OrderBy(i => i.FilePath, StringComparer.OrdinalIgnoreCase).ToList();

    #region 私有方法

    /// <summary>
    /// 执行 MCP 远程技能 — 对齐 TS executeRemoteSkill
    /// </summary>
    private async Task<SkillResult> ExecuteMcpSkillAsync(
        string skillName,
        Dictionary<string, JsonElement>? parameters,
        ExecutionContext ctx,
        CancellationToken cancellationToken) {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var mcpSkillProvider = _mcpSkillProvider ?? throw new InvalidOperationException("McpSkillProvider not available.");
        ctx.Logger?.LogInformation("执行 MCP 远程技能: {SkillName}", skillName);

        try {
            var result = await mcpSkillProvider.ExecuteMcpSkillAsync(skillName, parameters, ctx, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            ctx.Logger?.LogInformation("MCP 远程技能 {SkillName} 执行完成，耗时 {Ms}ms", skillName, stopwatch.ElapsedMilliseconds);
            return result with { DurationMs = stopwatch.ElapsedMilliseconds };
        } catch (OperationCanceledException) {
            return SkillResult.FailureResult(skillName, "MCP 远程技能执行被取消");
        } catch (Exception ex) {
            ctx.Logger?.LogError(ex, "MCP 远程技能 {SkillName} 执行失败", skillName);
            return SkillResult.FailureResult(skillName, $"MCP 远程技能执行失败: {ex.Message}");
        }
    }

    private void LoadBuiltInSkills() {
        RegisterSkill(BuiltIn.VerifySkill.CreateDefinition());
        RegisterSkill(BuiltIn.DebugSkill.CreateDefinition());
        RegisterSkill(BuiltIn.BatchSkill.CreateDefinition());
        RegisterSkill(BuiltIn.StuckSkill.CreateDefinition());
        RegisterSkill(BuiltIn.HunterSkill.CreateDefinition());
        RegisterSkill(BuiltIn.LoopSkill.CreateDefinition());
        RegisterSkill(BuiltIn.RememberSkill.CreateDefinition());
        RegisterSkill(BuiltIn.SimplifySkill.CreateDefinition());
        RegisterSkill(BuiltIn.SkillifySkill.CreateDefinition());
        RegisterSkill(BuiltIn.UpdateConfigSkill.CreateDefinition());
        RegisterSkill(BuiltIn.KeybindingsSkill.CreateDefinition());
    }

    /// <summary>加载随程序嵌入的 SKILL.md 技能资源（resources/skills/*/SKILL.md）。</summary>
    private void LoadBundledSkills() {
        var issues = new List<SkillLoadIssue>();
        foreach (var skill in BundledSkillCatalog.LoadAll(issues)) {
            _skills[skill.Name] = skill;
        }
        foreach (var issue in issues) {
            _loadIssues[issue.FilePath] = issue;
            _logger?.LogWarning("[Skill] 内置技能资源无效: {Path}: {Errors}", issue.FilePath, string.Join("; ", issue.Errors));
        }
    }

    /// <summary>
    /// 同步加载用户技能目录（~/.jcc/skills 下的 *.json 与 */SKILL.md）。
    /// <para>构造期调用，保证 SkillExists 同步语义；无效文件记录到 _loadIssues 而非静默丢弃。</para>
    /// </summary>
    private void LoadExternalSkillsSync() {
        try {
            if (!_files.DirectoryExists(_options.SkillsDirectory)) return;

            foreach (var jsonPath in _files.GetFiles(_options.SkillsDirectory, "*.json", SearchOption.AllDirectories)) {
                ReadExternalSkill(jsonPath, cancellationToken: CancellationToken.None);
            }
            foreach (var mdPath in _files.GetFiles(_options.SkillsDirectory, "SKILL.md", SearchOption.AllDirectories)) {
                ReadExternalSkill(mdPath, cancellationToken: CancellationToken.None);
            }
        } catch (Exception ex) {
            // 技能目录读取失败不应阻止启动，但要能被 /skills 看到
            _loadIssues[_options.SkillsDirectory] = new SkillLoadIssue {
                FilePath = _options.SkillsDirectory,
                Errors = ["读取用户技能目录失败: " + ex.Message]
            };
            _logger?.LogWarning(ex, "SkillService.LoadExternalSkillsSync 失败");
        }
    }

    /// <summary>读取单个用户技能文件 — 成功注册并移除旧问题，失败记录问题（报错先浮顶）。</summary>
    private void ReadExternalSkill(string filePath, CancellationToken cancellationToken) {
        try {
            var content = _files.ReadFileAsync(filePath, cancellationToken: cancellationToken).GetAwaiter().GetResult();  // style-allow: sync-block — 构造期一次读取用户技能目录, 保证 SkillExists 同步语义
            if (!content.Success) {
                _loadIssues[filePath] = new SkillLoadIssue {
                    FilePath = filePath,
                    Errors = ["无法读取文件: " + (content.ErrorMessage ?? "未知错误")]
                };
                return;
            }

            if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
                RegisterJsonSkill(filePath, content.Content);
                return;
            }

            var fallbackName = Path.GetFileName(Path.GetDirectoryName(filePath));
            var parsed = SkillMarkdownParser.Parse(content.Content, filePath, fallbackName);
            if (parsed.Skill is null) {
                _loadIssues[filePath] = new SkillLoadIssue { FilePath = filePath, Errors = parsed.Errors };
                _logger?.LogWarning("[Skill] 技能文件无效: {Path}: {Errors}", filePath, string.Join("; ", parsed.Errors));
                return;
            }

            var lastModified = _files.GetLastWriteTimeUtcAsync(filePath, cancellationToken).GetAwaiter().GetResult();  // style-allow: sync-block — 构造期一次读取用户技能目录, 保证 SkillExists 同步语义
            _skills[parsed.Skill.Name] = parsed.Skill with { LastModified = lastModified };
            _loadIssues.TryRemove(filePath, out _);
        } catch (Exception ex) {
            _loadIssues[filePath] = new SkillLoadIssue {
                FilePath = filePath,
                Errors = ["解析技能失败: " + ex.Message]
            };
            _logger?.LogWarning(ex, "[Skill] 读取技能文件失败: {Path}", filePath);
        }
    }

    private void RegisterJsonSkill(string filePath, string content) {
        try {
            var skill = RelaxedJsonSerializer.Deserialize(content, SkillsJsonContext.Default.SkillDefinition);
            if (skill is null) {
                _loadIssues[filePath] = new SkillLoadIssue { FilePath = filePath, Errors = ["JSON 内容为空或不是有效技能定义"] };
                return;
            }
            _skills[skill.Name] = skill with { SourcePath = filePath, SourceFormat = SkillSourceFormat.Json };
            _loadIssues.TryRemove(filePath, out _);
        } catch (JsonException ex) {
            _loadIssues[filePath] = new SkillLoadIssue { FilePath = filePath, Errors = ["JSON 解析失败: " + ex.Message] };
        }
    }

    private async Task LoadExternalSkillsAsync(CancellationToken cancellationToken) {
        try {
            if (!_files.DirectoryExists(_options.SkillsDirectory)) {
                _files.CreateDirectory(_options.SkillsDirectory);
                return;
            }

            var jsonFiles = _files.GetFiles(_options.SkillsDirectory, "*.json", System.IO.SearchOption.AllDirectories);
            var jsonTasks = jsonFiles.Select(filePath => LoadSkillFromJsonFileAsync(filePath, cancellationToken));
            await Task.WhenAll(jsonTasks).ConfigureAwait(false);

            var mdFiles = _files.GetFiles(_options.SkillsDirectory, "SKILL.md", System.IO.SearchOption.AllDirectories);
            var mdTasks = mdFiles.Select(filePath => LoadSkillFromMarkdownFileAsync(filePath, cancellationToken));
            await Task.WhenAll(mdTasks).ConfigureAwait(false);
        } catch (Exception ex) {
            // 技能加载失败不应阻止应用启动，但需记录日志
            _logger?.LogWarning(ex, "SkillService.LoadExternalSkillsAsync 失败");
        }
    }

    private async Task InitializeAsync(CancellationToken cancellationToken) {
        await LoadExternalSkillsAsync(cancellationToken).ConfigureAwait(false);

        if (_discoveryService != null) {
            try {
                var discovered = await _discoveryService.DiscoverAsync(cancellationToken).ConfigureAwait(false);
                foreach (var skill in discovered) {
                    if (skill.Definition != null) {
                        _skills.TryAdd(skill.Definition.Name, skill.Definition);
                    }
                }
            } catch (Exception ex) {
                // 技能发现失败不应阻止应用启动，但需记录日志
                _logger?.LogWarning(ex, "SkillService.DiscoverAsync 失败");
            }
        }
    }

    private async Task<SkillDefinition?> LoadSkillFromFileAsync(string skillName, ExecutionContext ctx) {
        var jsonPath = System.IO.Path.Combine(_options.SkillsDirectory, $"{skillName}.json");
        if (_files.FileExists(jsonPath)) {
            return await LoadSkillFromJsonFileAsync(jsonPath, ctx.CancellationToken).ConfigureAwait(false);
        }

        var mdPath = System.IO.Path.Combine(_options.SkillsDirectory, skillName, "SKILL.md");
        if (_files.FileExists(mdPath)) {
            return await LoadSkillFromMarkdownFileAsync(mdPath, ctx.CancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    private async Task<SkillDefinition?> LoadSkillFromJsonFileAsync(string filePath, CancellationToken cancellationToken) {
        try {
            var result = await _files.ReadFileAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.Success) {
                return null;
            }

            var skill = RelaxedJsonSerializer.Deserialize(result.Content, SkillsJsonContext.Default.SkillDefinition);
            if (skill != null) {
                var lastModified = await _files.GetLastWriteTimeUtcAsync(filePath, cancellationToken).ConfigureAwait(false);
                skill = skill with { SourcePath = filePath, SourceFormat = SkillSourceFormat.Json, LastModified = lastModified };
                _skills[skill.Name] = skill;
            }
            return skill;
        } catch {
            return null;
        }
    }

    private async Task<SkillDefinition?> LoadSkillFromMarkdownFileAsync(string filePath, CancellationToken cancellationToken) {
        try {
            var result = await _files.ReadFileAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.Success) {
                _loadIssues[filePath] = new SkillLoadIssue {
                    FilePath = filePath,
                    Errors = ["无法读取文件: " + (result.ErrorMessage ?? "未知错误")]
                };
                return null;
            }

            var fallbackName = Path.GetFileName(Path.GetDirectoryName(filePath));
            var parsed = SkillMarkdownParser.Parse(result.Content, filePath, fallbackName);
            if (parsed.Skill is null) {
                _loadIssues[filePath] = new SkillLoadIssue { FilePath = filePath, Errors = parsed.Errors };
                return null;
            }

            var skill = parsed.Skill with {
                LastModified = await _files.GetLastWriteTimeUtcAsync(filePath, cancellationToken).ConfigureAwait(false)
            };
            _skills[skill.Name] = skill;
            _loadIssues.TryRemove(filePath, out _);
            return skill;
        } catch (Exception ex) {
            _loadIssues[filePath] = new SkillLoadIssue {
                FilePath = filePath,
                Errors = ["解析技能失败: " + ex.Message]
            };
            return null;
        }
    }

    #endregion

    /// <summary>
    /// 异步释放资源 — await Actor 完全退出，消除显式锁 — TASK001
    /// </summary>
    public override async ValueTask DisposeAsync() {
        await _actor.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 技能服务 Actor — 串行化 ReloadAsync 操作，消除显式锁 — TASK001
    /// <para>命令通过 Channel 投递，Consumer 单线程串行处理，天然无竞态。</para>
    /// </summary>
    private sealed class SkillServiceActor : ActorBase<ReloadCmd, Unit> {
        private readonly SkillService _owner;
        private readonly ILogger<SkillService>? _logger;

        /// <summary>构造技能服务 Actor。</summary>
        /// <param name="owner">所属技能服务。</param>
        /// <param name="logger">日志记录器。</param>
        public SkillServiceActor(SkillService owner, ILogger<SkillService>? logger) : base(idempotencyStore: new IdempotencyStore()) {
            _owner = owner;
            _logger = logger;
        }

        protected override void Handle(ReloadCmd cmd, CancellationToken ct) { RegisterInFlight(HandleAsyncImpl(cmd, ct).AsTask()); }
        private async ValueTask HandleAsyncImpl(ReloadCmd cmd, CancellationToken ct) {
            try {
                var result = await _owner.ReloadInternalAsync(cmd.SkillName, cmd.Ctx, ct).ConfigureAwait(false);
                IdempotencyStore?.TryRegister(cmd.IdempotencyKey, result);
                cmd.OnSuccess(result);
            } catch (OperationCanceledException) { throw; } catch (Exception ex) { cmd.OnFailure(ex); }
        }

        protected override void OnConsumerError(Exception ex)
            => _logger?.LogWarning(ex, "SkillServiceActor 命令处理异常");
    }
}

/// <summary>
/// 技能重载 Actor 命令 — ReloadAsync 的 Actor 化封装 — TASK001
/// <para>消除 AsyncLock，改用 Actor 邮箱管道串行化重载操作（含文件 I/O）。</para>
/// </summary>
public sealed record ReloadCmd(
    string? SkillName,
    ExecutionContext Ctx,
    IdempotencyKey IdempotencyKey,
    Action<bool> OnSuccess,
    Action<Exception> OnFailure,
    Action<BackpressureSignal> OnBackpressure
) : IRequestCommand<bool> {
    /// <summary>从幂等缓存恢复结果 — 命中缓存时调用 OnSuccess 回调</summary>
    public bool TryRestoreFromCache(IIdempotencyStore store) {
        if (store.TryGetResult<bool>(IdempotencyKey, out var cached)) {
            OnSuccess(cached);
            return true;
        }
        return false;
    }
}