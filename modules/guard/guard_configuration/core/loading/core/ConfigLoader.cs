namespace Core.Configuration;

/// <summary>
/// 配置加载器 — 加载多源配置并合并为 WorkflowConfig,提供 settings.json/global.json/auth.json 的读写入口
/// </summary>
public partial class ConfigLoader {
    private readonly IProviderDefinitionRegistry _registry;
    private readonly SettingsMapper _settingsMapper;
    private readonly IModelConfigLoader? _modelConfigLoader;
    private readonly IProcessService? _processService;
    private readonly ILogger? _logger;

    /// <summary>
    /// 跳过 Provider API Key 验证 — 元命令模式（mcp_list/slash_call 等）不需要 LLM 服务，CI 环境无 API Key 时也能运行
    /// </summary>
    public bool SkipProviderValidation { get; set; }

    /// <summary>
    /// 构造配置加载器
    /// </summary>
    /// <param name="loggerFactory">日志工厂(可选)</param>
    /// <param name="registry">Provider 定义注册表(可选),默认创建内置注册表</param>
    /// <param name="settingsMapper">Settings 映射器(可选),默认创建内置映射器</param>
    /// <param name="modelConfigLoader">模型配置加载器(可选),用于灌入 vendor 模型数据</param>
    /// <param name="processService">进程服务(可选),apiKeyHelper 脚本执行用</param>
    public ConfigLoader(ILoggerFactory? loggerFactory = null, IProviderDefinitionRegistry? registry = null, SettingsMapper? settingsMapper = null, IModelConfigLoader? modelConfigLoader = null, IProcessService? processService = null) {
        _logger = loggerFactory?.CreateLogger<ConfigLoader>();
        _registry = registry ?? ProviderDefinitionRegistry.Create(modelConfigLoader ?? new ModelConfigLoader(), logger: loggerFactory?.CreateLogger<ProviderDefinitionRegistry>());
        _settingsMapper = settingsMapper ?? new SettingsMapper(_registry);
        _modelConfigLoader = modelConfigLoader;
        _processService = processService;
    }

    /// <summary>
    /// 加载配置（无 flag settings 来源）。
    /// </summary>
    public Task<WorkflowConfig> LoadConfigAsync(IFileSystem fs, CancellationToken cancellationToken = default)
        => LoadConfigAsync(fs, flagSettingsSource: null, cancellationToken);

    /// <summary>
    /// 加载配置，并可从 <c>--settings</c> 的 flag 来源额外加载一份设置。
    /// 配置优先级（从低到高）: UserSettings → ProjectSettings → LocalSettings → FlagSettings → PolicySettings → 环境变量 → Provider 定义环境变量
    /// </summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="flagSettingsSource">flag settings 文件路径或内联 JSON。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<WorkflowConfig> LoadConfigAsync(IFileSystem fs, string? flagSettingsSource, CancellationToken cancellationToken = default) {
        try {
            // Step 1: 并行加载多源配置 + 规则文件 + auth.json（4 路并行 I/O）
            var projectDir = fs.GetCurrentDirectory();
            var sources = await LoadConfigSourcesAsync(fs, flagSettingsSource, projectDir, cancellationToken).ConfigureAwait(false);
            var settings = sources.Settings;
            var policySettings = sources.PolicySettings;
            var flagSettings = sources.FlagSettings;
            var preloadedAuthData = sources.PreloadedAuthData;

            settings = PrepareSettings(settings);

            // Step 3: SettingsJson → WorkflowConfig（JSON 反序列化映射）
            var sw2 = PerfTimer.Start("  Step3-5 映射+EnvOverride+ApiKey");
            _settingsMapper.SkipProviderValidation = SkipProviderValidation;
            var config = _settingsMapper.ToWorkflowConfig(settings);
            config = SandboxPolicyResolver.Apply(config, policySettings, flagSettings);
            config = ManagedPolicyResolver.Apply(config, policySettings);

            // Step 4: 环境变量覆盖（Provider/Model/Endpoint 等，不含 API Key）
            config = await _settingsMapper.ApplyEnvOverridesAsync(config, settings).ConfigureAwait(false);

            // Step 5: 统一 API Key 解析（apiKeyHelper 脚本 → auth.json → Provider 专属变量）— auth.json 已在 Step 1 预读
            var resolvedApiKey = await ResolveApiKeyAsync(
                config.Provider.Vendor, config.Provider.Definition, fs, cancellationToken, preloadedAuthData, settings?.Current?.ApiKeyHelper).ConfigureAwait(false);
            config = config with { Provider = config.Provider with { ApiKey = resolvedApiKey } };
            sw2?.Stop();

            // Step 6: 规则赋值
            config = config with {
                ProjectRules = sources.ProjectRules,
                ExternalRules = sources.ExternalRules
            };

            // Step 7: Provider 验证已由 SettingsMapper.ApplyProviderSettings 处理（含 JCC_ENDPOINT 降级运行）
            // API Key 缺失检查由 pipeline 的 NonInteractiveApiKeyCheckStep 统一处理 (rc=4)，此处不重复检查

            return config;
        } catch (Exception ex) when (ex is not ConfigurationException) {
            throw new ConfigurationException("[GRD006] 加载配置失败", ex);
        }
    }

    private SettingsJson? PrepareSettings(SettingsJson? settings) {
        // Step 1.5: 将 SettingsJson.Vendor 模型数据灌入 ModelConfigLoader（唯一数据入口）
        if (_modelConfigLoader is not null) {
            var providers = VendorModelMapper.BuildProviders(settings);
            _modelConfigLoader.ApplyProviders(providers);
        }

        // Step 2: 注入 settings.env 到环境变量（低优先级，不覆盖已有环境变量；危险键黑名单拒绝）
        SettingsMapper.InjectEnvFromSettings(settings, _logger);

        // Step 2.1: settings.json current.debuglog=true 启用诊断日志（对齐 TS debuglog 键；
        // --debuglog/JCC_DEBUGLOG 更早生效，此处补 settings 来源，三入口同效）
        if (settings?.Current?.DebugLog == true) {
            Diag.EnableDebugLog();
        }

        // Step 2.5: 环境变量覆盖 SettingsJson — 集中启动参数解析（JCC_VENDOR/MODEL_ID/ENDPOINT/PROFILE）
        settings = EnvOverrideApplier.Apply(settings);

        // Step 2.6: 环境变量指定的模型可能不在 settings.json models 列表中（如 JCC_MODEL_ID 指定新模型）
        // 此时 ModelConfigLoader 中没有该模型的模态信息，需从模型 ID 推断并补注册
        EnsureEnvModelInConfig(settings);
        return settings;
    }

    private async Task<(
        SettingsJson? Settings,
        SettingsJson? PolicySettings,
        SettingsJson? FlagSettings,
        string? ProjectRules,
        List<RuleFile> ExternalRules,
        Dictionary<string, string>? PreloadedAuthData)> LoadConfigSourcesAsync(
        IFileSystem fs, string? flagSettingsSource, string projectDir, CancellationToken cancellationToken) {
        var sw = PerfTimer.Start("  Step1 并行I/O");
        var settingsTask = SettingsLoader.LoadAllSourcesAsync(
            fs,
            projectDir: projectDir,
            flagSettingsSource: flagSettingsSource,
            cancellationToken: cancellationToken,
            logger: _logger);
        // policy 源单独再读一次：合并后的 SettingsJson 已丢失来源，sandbox 策略锁/托管清单需要独立快照
        var policySettingsTask = SettingsLoader.LoadPolicySettingsAsync(fs, cancellationToken, _logger);
        // flag 源同样单独取快照：策略锁必须同时覆盖 flagSettings（基准 areSandboxSettingsLockedByPolicy）
        var flagSettingsTask = string.IsNullOrWhiteSpace(flagSettingsSource)
            ? Task.FromResult<SettingsJson?>(null)
            : SettingsLoader.LoadFlagSettingsAsync(fs, flagSettingsSource, cancellationToken, _logger);
        await using var rulesLoader = new ProjectRulesLoader(fs);
        var projectRulesTask = rulesLoader.LoadRulesAsync(projectDir, cancellationToken);
        var externalRulesLoader = new ExternalRulesLoader(fs);
        var externalRulesTask = externalRulesLoader.LoadProjectRulesAsync(projectDir, cancellationToken);
        var authTask = LoadAuthFileAsync(fs, cancellationToken);

        await Task.WhenAll(settingsTask, policySettingsTask, flagSettingsTask, projectRulesTask, externalRulesTask, authTask).ConfigureAwait(false);
        sw?.Stop();

        return (
            await settingsTask.ConfigureAwait(false),
            await policySettingsTask.ConfigureAwait(false),
            await flagSettingsTask.ConfigureAwait(false),
            await projectRulesTask.ConfigureAwait(false),
            await externalRulesTask.ConfigureAwait(false),
            await authTask.ConfigureAwait(false));
    }

    /// <summary>
    /// 仅加载并应用沙箱配置与企业托管策略（settings + flag + policy）— 供 Hub 模式等不构造 Provider 的启动路径复用。
    /// <para>Hub 模式跳过 <c>LoadConfigAsync</c> 以避免 Provider 注册表/模型目录开销，但 sandbox 策略锁与
    /// managed-settings 投影（customHeadersHelper / lockedEffortLevel）必须与直接连接路径同源同效。</para>
    /// </summary>
    /// <param name="config">已构造的基础配置（Provider 可由调用方决定）。</param>
    /// <param name="fs">文件系统。</param>
    /// <param name="flagSettingsSource">flag settings 文件路径或内联 JSON。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="logger">可选日志。</param>
    public static async Task<WorkflowConfig> ApplySandboxConfigAsync(
        WorkflowConfig config, IFileSystem fs, string? flagSettingsSource,
        CancellationToken cancellationToken = default, ILogger? logger = null) {
        var projectDir = fs.GetCurrentDirectory();
        var settings = await SettingsLoader.LoadAllSourcesAsync(
            fs, projectDir: projectDir, flagSettingsSource: flagSettingsSource,
            cancellationToken: cancellationToken, logger: logger).ConfigureAwait(false);
        var policySettings = await SettingsLoader.LoadPolicySettingsAsync(fs, cancellationToken, logger).ConfigureAwait(false);
        var flagSettings = string.IsNullOrWhiteSpace(flagSettingsSource)
            ? null
            : await SettingsLoader.LoadFlagSettingsAsync(fs, flagSettingsSource, cancellationToken, logger).ConfigureAwait(false);

        var sandboxConfig = SandboxPolicyResolver.Apply(
            SettingsMapper.ApplySandboxSettings(config, settings), policySettings, flagSettings);
        return ManagedPolicyResolver.Apply(sandboxConfig, policySettings);
    }

    /// <summary>
    /// 从 ~/.jcc/settings.yml 加载强类型配置（缺失时回退旧 settings.json）
    /// </summary>
    public static async Task<SettingsJson?> LoadSettingsJsonAsync(IFileSystem fs, CancellationToken cancellationToken = default) {
        var settingsPath = AppDataConstants.Paths.SettingsFilePath;

        return await ConfigFileFormat.ReadAsync(
            fs,
            settingsPath,
            json => RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 保存 SettingsJson 到 ~/.jcc/settings.yml
    /// </summary>
    public static async Task SaveSettingsJsonAsync(SettingsJson settings, IFileSystem fs, CancellationToken cancellationToken = default) {
        var settingsPath = AppDataConstants.Paths.SettingsFilePath;

        var json = RelaxedJsonSerializer.SerializeIndented(settings, ConfigIndentedJsonContext.Default);
        await ConfigFileFormat.WriteAsync(fs, settingsPath, json, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 统一 API Key 解析 — 按优先级从低到高: auth.json → Provider 专属环境变量
    /// apiKeyHelper（最高优先级）: settings.current.apiKeyHelper 脚本执行取 stdout
    /// </summary>
    public async Task<string> ResolveApiKeyAsync(string provider, IProviderDefinition? definition, IFileSystem fs, CancellationToken cancellationToken = default, Dictionary<string, string>? preloadedAuthData = null, string? apiKeyHelper = null) {
        var sources = new List<(string Source, string Key)>(3);

        // 优先级 0 (最高): apiKeyHelper 脚本执行（对齐 TS apiKeyHelper — 用户显式配置的辅助脚本）
        if (!string.IsNullOrWhiteSpace(apiKeyHelper) && _processService is not null) {
            try {
                var shell = OperatingSystem.IsWindows() ? ("cmd.exe", "/c") : ("bash", "-c");
                var result = await _processService.ExecuteAsync(new ProcessOptions {
                    FileName = shell.Item1,
                    Arguments = $"{shell.Item2} \"{apiKeyHelper}\"",
                    TimeoutMs = 10_000,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                }, cancellationToken).ConfigureAwait(false);

                if (result.Success && !string.IsNullOrWhiteSpace(result.StandardOutput)) {
                    var helperKey = result.StandardOutput.Trim();
                    sources.Add(("apiKeyHelper 脚本", helperKey));
                    return helperKey;
                }
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                _logger?.LogWarning(ex, "apiKeyHelper 脚本执行失败: {Script}", apiKeyHelper);
            }
        }

        // 优先级 1 (最低): auth.json（若调用方已预读则直接用，避免重复 I/O）
        var apiKey = preloadedAuthData is not null
            ? ResolveApiKeyFromAuth(preloadedAuthData, provider)
            : await LoadApiKeyFromJccAsync(provider, fs, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(apiKey))
            sources.Add(("auth.json", apiKey));

        // 优先级 2 (最高): Provider 专属环境变量（如 DEEPSEEK_API_KEY、OPENAI_API_KEY）
        string? providerEnvVarName = null;
        if (definition is not null) {
            var providerApiKey = definition.ResolveApiKeyFromEnv();
            if (!string.IsNullOrEmpty(providerApiKey)) {
                providerEnvVarName = definition.ApiKeyEnvironmentVariable ?? "provider-specific";
                sources.Add(($"{providerEnvVarName} 环境变量", providerApiKey));
                apiKey = providerApiKey;
            }
        } else {
            // 回退: definition 为 null（无 settings.json）时，根据 provider 名推断 API Key 环境变量名
            var inferredEnvVar = EnvOverrideApplier.InferApiKeyEnvVar(provider);
            if (inferredEnvVar is not null
                && Environment.GetEnvironmentVariable(inferredEnvVar) is { Length: > 0 } envValue) {
                sources.Add(($"{inferredEnvVar} 环境变量", envValue));
                apiKey = envValue;
            }
        }

        WarnOnApiKeyConflict(provider, sources);

        return apiKey;
    }

    /// <summary>
    /// 当多个 API Key 来源同时设置且值不同时，输出警告 — 避免静默覆盖导致 401 难以排查
    /// </summary>
    private static void WarnOnApiKeyConflict(string provider, List<(string Source, string Key)> sources) {
        if (sources.Count <= 1) return;

        var distinctKeys = sources.Select(s => s.Key).Distinct(StringComparer.Ordinal).ToList();
        if (distinctKeys.Count == 1) return;

        var used = sources[^1];
        var maskedKey = MaskKey(used.Key);
        var overridden = sources[..^1];

        var overriddenDesc = string.Join(", ", overridden.Select(s => $"{s.Source}({MaskKey(s.Key)})"));
        Diag.WriteNotice($"[WARN] API Key 来源冲突 | provider={provider} | 已设置 {sources.Count} 个来源: {overriddenDesc} → 最终使用 {used.Source}({maskedKey})");
        Diag.WriteNotice($"[WARN] 若遇到 401 认证失败，请检查 {used.Source} 是否有效，或清除冲突的环境变量");
    }

    /// <summary>
    /// 脱敏 API Key — 仅显示前 8 位和后 4 位，中间用 ... 替代
    /// <para>长度 ≤ 4 时完全遮蔽为 ***，避免短 key 被完整暴露。</para>
    /// </summary>
    internal static string MaskKey(string key) {
        if (string.IsNullOrEmpty(key)) return "<empty>";
        if (key.Length <= 4) return "***";
        if (key.Length <= 12) return $"{key[..4]}...";
        return $"{key[..8]}...{key[^4..]}";
    }

    /// <summary>
    /// 读取 auth.yml 文件内容（缺失时回退旧 auth.json）— 供并行预加载使用，与 settings/rules 并行避免串行 I/O
    /// </summary>
    private static async Task<Dictionary<string, string>?> LoadAuthFileAsync(IFileSystem fs, CancellationToken cancellationToken, AppDataPaths? paths = null) {
        var authPath = (paths ?? AppDataConstants.Paths).AuthFilePath;
        return await ConfigFileFormat.ReadAsync(
            fs,
            authPath,
            json => RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.DictionaryStringString),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 从已加载的 auth 数据中解析指定 provider 的 API Key（同步，无 I/O）
    /// </summary>
    private string ResolveApiKeyFromAuth(Dictionary<string, string>? authData, string provider) {
        if (authData is null || !authData.TryGetValue(provider, out var apiKey))
            return string.Empty;

        // C6: 解密 API Key — 检测 "dpapi:" 前缀,有则 DPAPI 解密,无则原样返回(旧明文兼容)
        apiKey = ApiKeyProtector.Decrypt(apiKey);

        // Azure 等复合格式：auth.json 中存储的是 JSON 对象而非纯 API Key
        var definition = _registry.TryGet(provider);
        if (definition is not null && definition.IsCompoundAuthFormat(apiKey)) {
            var compoundData = RelaxedJsonSerializer.Deserialize(apiKey, ConfigJsonContext.Default.DictionaryStringString);
            return definition.TryExtractApiKeyFromCompound(apiKey, out var extractedKey)
                ? extractedKey
                : compoundData?.GetValueOrDefault("apiKey", string.Empty) ?? string.Empty;
        }

        return apiKey;
    }

    /// <summary>
    /// 从 ~/.jcc/auth.json 加载指定 provider 的 API Key
    /// </summary>
    public async Task<string> LoadApiKeyFromJccAsync(string provider, IFileSystem fs, CancellationToken cancellationToken = default, AppDataPaths? paths = null) {
        var authData = await LoadAuthFileAsync(fs, cancellationToken, paths).ConfigureAwait(false);
        return ResolveApiKeyFromAuth(authData, provider);
    }

    /// <summary>
    /// 从 ~/.jcc/auth.json 读取已存储的 API Key（静态入口，供没有 ConfigLoader 实例的宿主使用）。
    /// 只做 DPAPI 解密，不解析供应商注册表的复合格式；键不存在或为空返回空串。
    /// </summary>
    public static async Task<string> LoadStoredApiKeyAsync(string provider, IFileSystem fs, CancellationToken cancellationToken = default, AppDataPaths? paths = null) {
        var authData = await LoadAuthFileAsync(fs, cancellationToken, paths).ConfigureAwait(false);
        if (authData is null || !authData.TryGetValue(provider, out var stored) || string.IsNullOrWhiteSpace(stored))
            return string.Empty;
        return ApiKeyProtector.Decrypt(stored);
    }

    /// <summary>
    /// 保存 API Key 到 ~/.jcc/auth.json — C6: Windows 用 DPAPI 加密,非 Windows 拒绝写明文
    /// </summary>
    public static async Task SaveApiKeyToJccAsync(string provider, string apiKey, IFileSystem fs, CancellationToken cancellationToken = default, ILogger? logger = null, AppDataPaths? paths = null) {
        var authPath = (paths ?? AppDataConstants.Paths).AuthFilePath;
        var directory = Path.GetDirectoryName(authPath);

        if (!string.IsNullOrEmpty(directory) && !fs.DirectoryExists(directory))
            fs.CreateDirectory(directory);

        // C6: 加密 API Key — Windows DPAPI 加密,非 Windows 降级为明文
        var storedValue = ApiKeyProtector.Encrypt(apiKey);
        if (ApiKeyProtector.IsSupported)
            logger?.LogInformation("API Key 已加密存储(DPAPI),provider={Provider}", provider);
        else
            logger?.LogWarning("API Key 明文存储(非 Windows 平台不支持 DPAPI),provider={Provider},建议使用环境变量", provider);

        try {
            await fs.EditFileAsync<bool>(authPath, async (bytes, ct) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                var authData = new Dictionary<string, string>();
                try {
                    authData = RelaxedJsonSerializer.Deserialize(ConfigFileFormat.ToJson(authPath, content), ConfigJsonContext.Default.DictionaryStringString) ?? new Dictionary<string, string>();
                } catch (Exception ex) {
                    logger?.LogWarning(ex, "Failed to read auth file '{AuthPath}'", authPath);
                }
                authData[provider] = storedValue;
                var outputJson = RelaxedJsonSerializer.SerializeCompact(authData, ConfigJsonContext.Default);
                var newBytes = FileEncodingDetector.EncodeString(ConfigFileFormat.FromJson(authPath, outputJson), encoding);
                return new EditFileTransformResult<bool>(newBytes, true);
            }, cancellationToken).ConfigureAwait(false);
        } catch (FileNotFoundException) {
            var authData = new Dictionary<string, string> { [provider] = storedValue };
            var outputJson = RelaxedJsonSerializer.SerializeCompact(authData, ConfigJsonContext.Default);
            await ConfigFileFormat.WriteAsync(fs, authPath, outputJson, cancellationToken).ConfigureAwait(false);
        }

        // 写后重读自证：写入成功不等于下次启动读得回（加密/编码/YAML 往返任一处不对称都会伪装成成功）
        var persisted = await LoadStoredApiKeyAsync(provider, fs, cancellationToken, paths).ConfigureAwait(false);
        if (!string.Equals(persisted, apiKey, StringComparison.Ordinal)) {
            throw new InvalidOperationException(
                $"保存 API Key 后回读 {authPath} 的 {provider} 与写入值不一致：密钥未真正落盘，请检查文件是否可写/被占用后重试。");
        }
    }

    /// <summary>
    /// 从 ~/.jcc/auth.yml 移除指定 provider 的 API Key（缺失时回退旧 auth.json）。
    /// 文件或键不存在返回 false；文件内容损坏时抛 <see cref="InvalidDataException"/> 而不是覆盖写回，
    /// 避免误删其他供应商的密钥。
    /// </summary>
    /// <param name="provider">供应商键（与 auth.yml 的键一致）</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="paths">应用数据路径（默认全局配置）</param>
    /// <returns>是否真正移除了一个存在的键</returns>
    public static async Task<bool> RemoveApiKeyFromJccAsync(string provider, IFileSystem fs, CancellationToken cancellationToken = default, AppDataPaths? paths = null) {
        var authPath = (paths ?? AppDataConstants.Paths).AuthFilePath;
        if (!fs.FileExists(authPath) && !(ConfigFileFormat.IsYaml(authPath) && fs.FileExists(ConfigFileFormat.LegacyJsonPath(authPath))))
            return false;

        var removed = false;
        await fs.EditFileAsync<bool>(authPath, (bytes, _) => {
            var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
            Dictionary<string, string>? authData;
            try {
                authData = RelaxedJsonSerializer.Deserialize(ConfigFileFormat.ToJson(authPath, content), ConfigJsonContext.Default.DictionaryStringString);
            } catch (Exception ex) when (ex is JsonException or InvalidOperationException) {
                throw new InvalidDataException($"{authPath} 不是合法的 auth 配置，已中止移除以免覆盖其他供应商密钥", ex);
            }
            authData ??= new Dictionary<string, string>();
            removed = authData.Remove(provider);
            var outputJson = RelaxedJsonSerializer.SerializeCompact(authData, ConfigJsonContext.Default);
            var newBytes = FileEncodingDetector.EncodeString(ConfigFileFormat.FromJson(authPath, outputJson), encoding);
            return Task.FromResult(new EditFileTransformResult<bool>(newBytes, true));
        }, cancellationToken).ConfigureAwait(false);
        if (!removed) return false;

        // 删除后重读自证：避免「提示已移除、重启还有」
        var persisted = await LoadStoredApiKeyAsync(provider, fs, cancellationToken, paths).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(persisted)) {
            throw new InvalidOperationException(
                $"移除 API Key 后回读 {authPath} 仍存在 {provider}：删除未真正生效，请检查文件是否被其他程序占用后重试。");
        }
        return true;
    }

    /// <summary>
    /// 从 ~/.jcc/settings.yml 读取指定键的值（缺失时回退旧 settings.json；兼容旧版扁平 KV 格式）
    /// </summary>
    public static async Task<string?> LoadSettingFromSettingsJsonAsync(string key, IFileSystem fs, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var settingsPath = AppDataConstants.Paths.SettingsFilePath;

        return await ConfigFileFormat.ReadAsync(
            fs,
            settingsPath,
            json => TryGetSettingFromJson(json, key),
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 从 ~/.jcc/settings.yml 读取指定键的值（缺失时回退旧 settings.json；兼容旧版扁平 KV 格式）
    /// <para>P1-3: 原 Lazy&lt;T&gt; 同步入口；IFileSystem 异步化后改为 async，PhysicalFileSystem UTF-8 走 mmap 同步完成，实际不阻塞。</para>
    /// </summary>
    public static async Task<string?> LoadSettingFromSettingsJson(string key, IFileSystem fs, ILogger? logger = null) {
        var settingsPath = AppDataConstants.Paths.SettingsFilePath;

        return await ConfigFileFormat.ReadAsync(
            fs,
            settingsPath,
            json => TryGetSettingFromJson(json, key),
            logger).ConfigureAwait(false);
    }

    /// <summary>
    /// 从 settings.json 文本中按键名获取值（兼容旧版扁平 KV 格式）
    /// 优先尝试强类型反序列化，回退到扁平 KV 格式
    /// </summary>
    private static string? TryGetSettingFromJson(string json, string key) {
        // 嵌套键（model / permissions.defaultMode）走路径读取 —— 它们不在 current.<key> 上，
        // 用扁平键读恒为 null，于是 config_get 显示「未设置」而磁盘上明明有值（TASK090）
        if (ConfigKeyRegistry.PathOf(key) is { } path)
            return TryGetNestedSetting(json, path);

        var settings = RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson);
        if (settings is not null) {
            var value = GetSettingByKey(settings, key);
            if (value is not null) return value;
        }

        return null;
    }
}
