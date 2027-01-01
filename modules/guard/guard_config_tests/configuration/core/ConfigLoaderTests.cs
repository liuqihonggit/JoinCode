
namespace Core.Tests.Configuration;

/// <summary>
/// 与 SettingsLoaderTests / ProjectRulesLoaderTests 共享 AppDataConstants 全局状态，需串行执行避免相互污染
/// 测试使用真实 ~/.jcc/auth.json 的 API Key，但隔离 AppData 目录避免读取用户实际配置
/// </summary>
[Collection("AppDataConstantsCollection")]
public class ConfigLoaderTests : IDisposable {
    private static readonly IModelConfigLoader Loader = new ModelConfigLoader();
    private static readonly string DefaultOpenAiModelId = Loader.GetDefaultModelId("openai");

    private readonly string? _originalAppDataFolder;
    private readonly string? _originalProvider;
    private readonly string? _originalModelId;
    private readonly string? _originalAgnesApiKey;
    private readonly string? _originalOpenAiApiKey;
    private readonly string? _originalCodeExecutionTimeout;
    private readonly string? _originalCodeExecutionMaxMemory;
    private readonly string _tempAppDataDir;
    private readonly IFileSystem _fs = TestFileSystem.Current;
    private readonly ConfigLoader _loader;
    private bool _disposed;

    public ConfigLoaderTests() {
        _originalAppDataFolder = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.AppDataFolder);
        _originalProvider = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.Vendor);
        _originalModelId = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.ModelId);
        _originalAgnesApiKey = Environment.GetEnvironmentVariable(ProviderEnvVarEnumConstants.AgnesApiKey);
        _originalOpenAiApiKey = Environment.GetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey);
        _originalCodeExecutionTimeout = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.CodeExecutionTimeout);
        _originalCodeExecutionMaxMemory = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.CodeExecutionMaxMemory);

        // 隔离: 使用临时目录避免读取用户实际的 ~/.jcc/settings.json
        _tempAppDataDir = $"/test/jcc-test-config-{Guid.NewGuid():N}";
        _fs.CreateDirectory(_tempAppDataDir);
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.AppDataFolder, _tempAppDataDir);

        // 刷新 AppDataConstants.Paths 以反映新的环境变量
        AppDataConstants.Paths = AppDataPaths.FromEnvironment();

        // 在临时目录写入 settings.json，提供 vendor 和 model 配置
        var settingsJson = """{"vendor":{"openai":{"protocol":"openai-compatible","apiKeyEnvVar":"OPENAI_API_KEY","model":"test-model","models":[{"id":"test-model","displayName":"GPT-4o","contextWindow":128000,"aliases":["4o","default"],"capabilities":{"fastMode":true,"modalities":["text","readImage","readPdf","toolUse"]}},{"id":"test-model-mini","displayName":"GPT-4o Mini","contextWindow":128000,"aliases":["mini","fast"],"capabilities":{"fastMode":true,"modalities":["text","readImage","readPdf","toolUse"]}}]},"anthropic":{"protocol":"anthropic","apiKeyEnvVar":"ANTHROPIC_API_KEY","model":"claude-opus-4-7","models":[{"id":"claude-opus-4-7","displayName":"Claude Opus 4.7","contextWindow":1000000,"aliases":["opus"],"capabilities":{"thinkingMode":true,"modalities":["text","readImage","readPdf","thinking","toolUse"]}},{"id":"claude-sonnet-4-6","displayName":"Claude Sonnet 4.6","contextWindow":1000000,"aliases":["sonnet"],"capabilities":{"fastMode":true,"modalities":["text","readImage","readPdf","thinking","toolUse"]}}]}},"current":{"vendor":"openai","model":"test-model"}}""";
        _ = _fs.WriteAllText(AppDataConstants.Paths.SettingsFilePath, settingsJson);

        // 覆盖用户级环境变量（JCC_VENDOR 可能存在于用户级环境变量中）
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.Vendor, VendorKind.OpenAi.ToValue());
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.ModelId, null);

        // 在临时目录和 settings.json 准备好之后创建 ConfigLoader，
        // 传入自定义 ProviderDefinitionRegistry，确保 CI 环境也能找到 openai/anthropic 等 Provider
        _loader = new ConfigLoader(registry: new TestProviderDefinitionRegistry());
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.AppDataFolder, _originalAppDataFolder);
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.Vendor, _originalProvider);
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.ModelId, _originalModelId);
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.AgnesApiKey, _originalAgnesApiKey);
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, _originalOpenAiApiKey);
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.CodeExecutionTimeout, _originalCodeExecutionTimeout);
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.CodeExecutionMaxMemory, _originalCodeExecutionMaxMemory);

        // 恢复 AppDataConstants.Paths
        AppDataConstants.Paths = AppDataPaths.FromEnvironment();

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task LoadConfig_WithRealApiKeyFromEnv_ShouldHaveApiKey() {
        // 使用真实 API Key（从环境变量或 ~/.jcc/auth.json 读取）
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        Assert.False(string.IsNullOrWhiteSpace(config.Provider.ApiKey),
            $"API Key 应从环境变量加载，但为空。Provider={config.Provider.Vendor}");
    }

    /// <summary>
    /// debuglog 键接线 — settings.json current.debuglog=true 时启用诊断日志
    /// （对齐 TS debuglog 键；--debuglog/JCC_DEBUGLOG 更早生效，三入口同效）。
    /// </summary>
    [Fact]
    public async Task LoadConfig_DebugLogTrue_EnablesDiag() {
        Diag.ResetRuntimeDebugLogForTest();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, "sk-test-debuglog-key");
        try {
            var settingsJson = """{"vendor":{"openai":{"protocol":"openai-compatible","apiKeyEnvVar":"OPENAI_API_KEY","model":"test-model","models":[{"id":"test-model","displayName":"GPT-4o","contextWindow":128000,"aliases":["default"],"capabilities":{"modalities":["text","toolUse"]}}]}},"current":{"profile":"openai","debuglog":true}}""";
            _ = _fs.WriteAllText(AppDataConstants.Paths.SettingsFilePath, settingsJson);

            await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

            Diag.IsDebugLog.Should().BeTrue("settings.json current.debuglog=true 应启用诊断日志");
        } finally {
            Diag.ResetRuntimeDebugLogForTest();
            Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, _originalOpenAiApiKey);
        }
    }

    [Fact]
    public async Task LoadConfig_ManagedSettings_AppliesPolicyLockAndManagedLists() {
        var managedPath = Path.Combine(_tempAppDataDir, "managed-settings.json");
        _ = _fs.WriteAllText(managedPath, """
        {"current":{"sandbox":{"enabled":true,"autoAllowBashIfSandboxed":false,"network":{"allowManagedDomainsOnly":true,"allowedDomains":["policy.example"]},"filesystem":{"allowManagedReadPathsOnly":true,"allowRead":["/policy/read"]}}}}
        """);
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, "sk-test-managed-policy");

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        config.SandboxPolicy.Locked.Should().BeTrue("policy 显式定义 enabled/autoAllowBashIfSandboxed，必须锁本地 /sandbox 修改");
        config.SandboxPolicy.LockedKeys.Should().Contain(SandboxPolicyResolver.KeyEnabled)
            .And.Contain(SandboxPolicyResolver.KeyAutoAllow);
        config.Sandbox.Enabled.Should().BeTrue("policy 的 enabled=true 参与 5 源合并");
        config.Sandbox.Network.AllowedDomains.Should().Equal(["policy.example"], "allowManagedDomainsOnly 只认 policy 源");
        config.Sandbox.Filesystem.AllowRead.Should().Equal(["/policy/read"], "allowManagedReadPathsOnly 只认 policy 源");
    }

    [Fact]
    public async Task LoadConfig_FlagSettingsFile_AppliesPolicyLock() {
        var flagPath = Path.Combine(_tempAppDataDir, "flag-settings.json");
        _ = _fs.WriteAllText(flagPath, """
        {"current":{"sandbox":{"enabled":true}}}
        """);
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, "sk-test-flag-policy");

        var config = await _loader.LoadConfigAsync(_fs, flagSettingsSource: flagPath).ConfigureAwait(true);

        config.Sandbox.Enabled.Should().BeTrue("flagSettings 参与 5 源合并");
        config.SandboxPolicy.Locked.Should().BeTrue("flagSettings 显式定义 enabled，必须锁本地 /sandbox 修改");
        config.SandboxPolicy.LockedKeys.Should().Equal([SandboxPolicyResolver.KeyEnabled]);
    }

    [Fact]
    public async Task LoadConfig_FlagSettingsInlineJson_AppliesPolicyLock() {
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, "sk-test-flag-policy");

        var config = await _loader.LoadConfigAsync(
            _fs,
            flagSettingsSource: """{"current":{"sandbox":{"enabled":false}}}""").ConfigureAwait(true);

        config.SandboxPolicy.Locked.Should().BeTrue("内联 flag JSON 与文件形式必须同语义");
        config.SandboxPolicy.LockedKeys.Should().Equal([SandboxPolicyResolver.KeyEnabled]);
    }

    [Fact]
    public async Task ApplySandboxConfig_ManagedPolicy_AppliesLockedEffortForHubPath() {
        var managedPath = Path.Combine(_tempAppDataDir, "managed-settings.yml");
        _ = _fs.WriteAllText(managedPath, """
        {"current":{"customHeadersHelper":"echo managed-header","lockedEffortLevel":"xhigh"}}
        """);
        var previousMaster = Environment.GetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS");
        var previousHeaders = Environment.GetEnvironmentVariable("JCC_MANAGED_CUSTOM_HEADERS");
        var previousLocked = Environment.GetEnvironmentVariable("JCC_MANAGED_LOCKED_EFFORT");
        try {
            Environment.SetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS", "0");
            Environment.SetEnvironmentVariable("JCC_MANAGED_CUSTOM_HEADERS", "1");
            Environment.SetEnvironmentVariable("JCC_MANAGED_LOCKED_EFFORT", "1");

            var off = await ConfigLoader.ApplySandboxConfigAsync(new WorkflowConfig(), _fs, flagSettingsSource: null).ConfigureAwait(true);
            off.LockedEffortLevel.Should().BeNull("总开关关闭时 Hub 路径不应用托管策略");
            off.Provider.CustomHeadersHelper.Should().BeNull();

            Environment.SetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS", "1");
            var on = await ConfigLoader.ApplySandboxConfigAsync(new WorkflowConfig(), _fs, flagSettingsSource: null).ConfigureAwait(true);
            on.LockedEffortLevel.Should().Be("max", "Hub 路径必须与直接连接路径同样投影 lockedEffortLevel（xhigh→max）");
            on.Provider.CustomHeadersHelper.Should().Be("echo managed-header");
        } finally {
            Environment.SetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS", previousMaster);
            Environment.SetEnvironmentVariable("JCC_MANAGED_CUSTOM_HEADERS", previousHeaders);
            Environment.SetEnvironmentVariable("JCC_MANAGED_LOCKED_EFFORT", previousLocked);
        }
    }

    [Fact]
    public async Task ApplySandboxConfig_FlagSettings_AppliesPolicyLockForHubPath() {
        var flagPath = Path.Combine(_tempAppDataDir, "hub-flag-settings.json");
        _ = _fs.WriteAllText(flagPath, """{"current":{"sandbox":{"enabled":true}}}""");

        var config = await ConfigLoader.ApplySandboxConfigAsync(
            new WorkflowConfig(), _fs, flagPath).ConfigureAwait(true);

        config.Sandbox.Enabled.Should().BeTrue("Hub 模式也必须消费 flag settings");
        config.SandboxPolicy.Locked.Should().BeTrue();
        config.SandboxPolicy.LockedKeys.Should().Equal([SandboxPolicyResolver.KeyEnabled]);
    }

    [Fact]
    public async Task LoadConfig_DebugLogAbsentOrFalse_DiagUnchanged() {
        Diag.ResetRuntimeDebugLogForTest();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, "sk-test-debuglog-key");
        try {
            var settingsJson = """{"vendor":{"openai":{"protocol":"openai-compatible","apiKeyEnvVar":"OPENAI_API_KEY","model":"test-model","models":[{"id":"test-model","displayName":"GPT-4o","contextWindow":128000,"aliases":["default"],"capabilities":{"modalities":["text","toolUse"]}}]}},"current":{"profile":"openai","debuglog":false}}""";
            _ = _fs.WriteAllText(AppDataConstants.Paths.SettingsFilePath, settingsJson);

            await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

            Diag.IsDebugLog.Should().BeFalse("debuglog=false 不应启用诊断日志");
        } finally {
            Diag.ResetRuntimeDebugLogForTest();
            Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, _originalOpenAiApiKey);
        }
    }

    [Fact]
    public async Task LoadConfig_ShouldHaveValidProvider() {
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        Assert.False(string.IsNullOrWhiteSpace(config.Provider.Vendor));
        Assert.False(string.IsNullOrWhiteSpace(config.Provider.ModelId));
    }

    [Fact]
    public async Task LoadConfig_ShouldHaveDefaultCodeExecutionConfig() {
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        Assert.NotNull(config.CodeExecution);
        Assert.Equal(10, config.CodeExecution.ExecutionTimeoutSeconds);
        Assert.Equal(100, config.CodeExecution.MaxMemoryMB);
        Assert.False(config.CodeExecution.AllowNetworkAccess);
    }

    [Fact]
    public async Task LoadConfig_ShouldHaveDefaultBridgeConfig() {
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        Assert.NotNull(config.Bridge);
    }

    [Fact]
    public async Task LoadConfig_JccEnvVarsOverrideDefaults() {
        // 设置环境变量覆盖 Provider 和 ModelId
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.Vendor, "anthropic");
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.ModelId, "claude-opus-4-7");
        // 清除其他 Provider 专属环境变量，让 ANTHROPIC_API_KEY 生效
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.AgnesApiKey, null);
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, null);
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.AnthropicApiKey, realKey);

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        Assert.Equal("anthropic", config.Provider.Vendor);
        Assert.Equal("claude-opus-4-7", config.Provider.ModelId);
        Assert.Equal(realKey, config.Provider.ApiKey);
    }

    [Fact]
    public async Task LoadConfig_CodeExecutionEnvVars() {
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.CodeExecutionTimeout, "60");
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.CodeExecutionMaxMemory, "512");
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        Assert.Equal(60, config.CodeExecution.ExecutionTimeoutSeconds);
        Assert.Equal(512, config.CodeExecution.MaxMemoryMB);
    }

    [Fact]
    public async Task LoadConfig_ProviderEnvKeyUsed() {
        // Provider 专属环境变量提供 API Key
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var config = await _loader.LoadConfigAsync(_fs).ConfigureAwait(true);

        Assert.Equal(realKey, config.Provider.ApiKey);
    }

    /// <summary>
    /// Bug 26 (EC4): --vendor non-existent --model test-model → 应抛 ConfigurationException (rc=2)，
    /// 而非跳过 vendor 验证后到 ApiKeyCheck 返回 rc=4 (ApiKeyMissing)。
    /// 根因: SettingsMapper.ApplyProviderSettings 当 profile.Model 非空时直接设置 ModelId，
    /// 跳过 vendor 存在性验证（definition 为 null 时未抛异常）。
    /// </summary>
    [Fact]
    public async Task LoadConfig_UnknownVendorWithModel_ThrowsConfigurationException() {
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.Vendor, "non-existent-vendor");
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.ModelId, "test-model");
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var sharedModelLoader = new ModelConfigLoader();
        var registry = new TestProviderDefinitionRegistry(sharedModelLoader);
        var loader = new ConfigLoader(registry: registry, modelConfigLoader: sharedModelLoader);

        var ex = await Assert.ThrowsAsync<ConfigurationException>(() => loader.LoadConfigAsync(_fs));

        Assert.Contains("non-existent-vendor", ex.Message);
    }

    /// <summary>
    /// JCC_MODEL_ID 指定未在 settings.json models 列表注册的模型 → 无条件抛 ConfigurationException[GRD016]
    /// </summary>
    [Fact]
    public async Task LoadConfig_UnknownModelId_ThrowsConfigurationException() {
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.ModelId, "gpt-5-turbo-test-unregistered");
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var sharedModelLoader = new ModelConfigLoader();
        var registry = new TestProviderDefinitionRegistry(sharedModelLoader);
        var loader = new ConfigLoader(registry: registry, modelConfigLoader: sharedModelLoader);

        var ex = await Assert.ThrowsAsync<ConfigurationException>(() => loader.LoadConfigAsync(_fs));

        Assert.Contains("[GRD016]", ex.Message);
        Assert.Contains("gpt-5-turbo-test-unregistered", ex.Message);
    }

    /// <summary>
    /// models 列表为空且 autoFetchModels=true → 跳过 GRD016 检查
    /// 首次运行时骨架 models 为空,AutoFetchModels 会在后台异步拉取填充
    /// </summary>
    [Fact]
    public async Task LoadConfig_EmptyModelsWithAutoFetch_ShouldNotThrow() {
        // Given: settings.json 中 models 为空，autoFetchModels=true
        var settingsJson = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["openai"] = new ProfileSettings {
                    Provider = "openai",
                    Protocol = "openai-compatible",
                    Endpoint = "https://api.openai.com/v1",
                    ApiKeyEnvVar = "OPENAI_API_KEY",
                    Model = "gpt-5-turbo-test-unregistered",
                    Models = new List<ModelItemConfig>(),
                    ModelsEndpoint = "models",
                },
            },
            Current = new CurrentSettings { Profile = "openai" },
            AutoFetchModels = true,
        };

        var path = AppDataConstants.Paths.SettingsFilePath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) _fs.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(settingsJson, ConfigIndentedJsonContext.Default.SettingsJson);
        await _fs.WriteAllText(path, json);

        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.ModelId, "gpt-5-turbo-test-unregistered");
        var realKey = TestConfiguration.GetRealApiKey();
        Environment.SetEnvironmentVariable(ProviderEnvVarEnumConstants.OpenAiApiKey, realKey);

        var sharedModelLoader = new ModelConfigLoader();
        var registry = new TestProviderDefinitionRegistry(sharedModelLoader);
        var loader = new ConfigLoader(registry: registry, modelConfigLoader: sharedModelLoader);

        // When & Then: 不应抛 GRD016 异常
        var config = await loader.LoadConfigAsync(_fs).ConfigureAwait(true);
        config.Should().NotBeNull();
        config.Provider.Vendor.Should().Be("openai");
        config.Provider.ModelId.Should().Be("gpt-5-turbo-test-unregistered");
    }

    /// <summary>
    /// 测试专用 Provider 注册表 — 不依赖全局 settings.json，注册所有测试需要的 Provider
    /// </summary>
    private sealed class TestProviderDefinitionRegistry : IProviderDefinitionRegistry {
        private readonly Dictionary<string, IProviderDefinition> _definitions;

        public TestProviderDefinitionRegistry() : this(new ModelConfigLoader()) { }

        /// <summary>
        /// 用外部传入的 ModelConfigLoader 构造 — 用于 EnsureEnvModelInConfig 测试，
        /// 使 ConfigLoader._modelConfigLoader 与 ProviderDefinition 共享同一实例
        /// </summary>
        public TestProviderDefinitionRegistry(IModelConfigLoader loader) {
            _definitions = new Dictionary<string, IProviderDefinition>(StringComparer.OrdinalIgnoreCase) {
                ["openai"] = new OpenAiCompatibleProviderDefinition(loader, "openai", "OPENAI_API_KEY"),
                ["anthropic"] = new AnthropicCompatibleProviderDefinition(loader, "anthropic", "ANTHROPIC_API_KEY"),
                ["deepseek"] = new OpenAiCompatibleProviderDefinition(loader, "deepseek", "DEEPSEEK_API_KEY"),
                ["azure"] = new AzureProviderDefinition(loader),
            };
        }

        public IProviderDefinition? TryGet(string providerName) => _definitions.GetValueOrDefault(providerName);
        public bool Contains(string providerName) => _definitions.ContainsKey(providerName);
        public string[] GetRegisteredProviders() => _definitions.Keys.ToArray();
    }
}