#pragma warning disable JCC3010, JCC3011, JCC3012
// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Guard.Tests.Configuration;

/// <summary>
/// SettingsLoader BDD 测试
/// 验证 5 层配置来源优先级 + 合并策略
/// 与 ProjectRulesLoaderTests 共享 AppDataConstants 全局状态,需串行执行避免相互污染
/// </summary>
[Collection("AppDataConstantsCollection")]
public class SettingsLoaderTests : IDisposable {
    private static readonly IModelConfigLoader Loader = new ModelConfigLoader();
    private static readonly string DefaultOpenAiModelId = Loader.GetDefaultModelId("openai");
    private static readonly string DefaultAnthropicModelId = Loader.GetDefaultModelId("anthropic");

    private readonly string _tempDir;
    private readonly string _projectAppDataDir;
    private readonly string _userAppDataDir;
    private readonly string? _originalAppDataFolder;
    private readonly string? _originalSettingsFileName;
    private readonly EnvVarScope _envScope;
    private readonly IFileSystem _fs = TestFileSystem.Current;
    private bool _disposed;

    public SettingsLoaderTests() {
        _tempDir = $"/test/jcc_settings_test_{Guid.NewGuid().ToString("N")[..8]}";
        _fs.CreateDirectory(_tempDir);

        // 项目设置目录: _tempDir/.jcc/
        _projectAppDataDir = Path.Combine(_tempDir, AppDataConstants.AppDataFolder);
        _fs.CreateDirectory(_projectAppDataDir);

        // 用户设置隔离目录（绝对路径）
        _userAppDataDir = $"/test/jcc_settings_user_{Guid.NewGuid().ToString("N")[..8]}";
        _fs.CreateDirectory(_userAppDataDir);

        // 先清除环境变量，确保读取到 backing field 的真实值
        _envScope = EnvVarScope.Set(JccEnvVarEnumConstants.AppDataFolder, null);

        _originalAppDataFolder = AppDataConstants.AppDataFolder;
        _originalSettingsFileName = AppDataConstants.SettingsFileName;

        // 用户设置: 通过环境变量覆盖为临时绝对路径，GetUserSettingsPath 的 IsPathRooted 分支直接使用
        _envScope.Add(JccEnvVarEnumConstants.AppDataFolder, _userAppDataDir);
        AppDataConstants.Paths = AppDataPaths.FromEnvironment(); // 刷新 Paths 实例
        AppDataConstants.SettingsFileName = "settings.json";
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        // 还原全局 AppDataConstants,避免污染后续测试
        _envScope.DisposeSafe();
        AppDataConstants.Paths = AppDataPaths.FromEnvironment(); // 恢复 Paths 实例
    }

    #region 场景1: 多源加载 + 优先级合并

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_用户设置和项目设置_When_加载全部_Then_项目设置覆盖用户设置() {
        // Given: 用户设置 profile 指向 openai, 项目设置 profile 指向 anthropic
        var userSettings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["openai"] = new ProfileSettings { Model = DefaultOpenAiModelId },
            },
            Current = new CurrentSettings { Profile = "openai" },
        };
        var projectSettings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["anthropic"] = new ProfileSettings { Model = DefaultAnthropicModelId },
            },
            Current = new CurrentSettings { Profile = "anthropic" },
        };

        await WriteSettingsAsync(GetUserSettingsPath(), userSettings).ConfigureAwait(true);
        await WriteProjectSettingsAsync(projectSettings).ConfigureAwait(true);

        // When: 加载全部来源
        var result = await SettingsLoader.LoadAllSourcesAsync(_fs, projectDir: _tempDir).ConfigureAwait(true);

        // Then: 项目设置覆盖用户设置 — profile 指向 anthropic
        result.Current.Should().NotBeNull();
        result.Current!.Profile.Should().Be("anthropic");
        result.TryGetActiveProfile(out var activeProfile).Should().BeTrue();
        var resolvedProfile = activeProfile ?? throw new InvalidOperationException("激活预设应存在");
        resolvedProfile.Model.Should().Be(DefaultAnthropicModelId);
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_用户设置和本地设置_When_加载全部_Then_本地设置覆盖用户设置() {
        // Given: 用户设置 language=en-US, 本地设置 language=zh-CN
        var userSettings = new SettingsJson { Current = new CurrentSettings { Language = "en-US" } };
        var localSettings = new SettingsJson { Current = new CurrentSettings { Language = "zh-CN" } };

        await WriteSettingsAsync(GetUserSettingsPath(), userSettings).ConfigureAwait(true);
        await WriteLocalSettingsAsync(localSettings).ConfigureAwait(true);

        // When
        var result = await SettingsLoader.LoadAllSourcesAsync(_fs, projectDir: _tempDir).ConfigureAwait(true);

        // Then
        result.Current.Should().NotBeNull();
        result.Current!.Language.Should().Be("zh-CN");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_用户设置有env_项目设置也有env_When_加载全部_Then_env字典合并() {
        // Given
        var userSettings = new SettingsJson { Current = new CurrentSettings { Env = new Dictionary<string, string> { ["KEY1"] = "user1", ["KEY2"] = "user2" } } };
        var projectSettings = new SettingsJson { Current = new CurrentSettings { Env = new Dictionary<string, string> { ["KEY2"] = "project2", ["KEY3"] = "project3" } } };

        await WriteSettingsAsync(GetUserSettingsPath(), userSettings).ConfigureAwait(true);
        await WriteProjectSettingsAsync(projectSettings).ConfigureAwait(true);

        // When
        var result = await SettingsLoader.LoadAllSourcesAsync(_fs, projectDir: _tempDir).ConfigureAwait(true);

        // Then: 字典合并，高优先级覆盖
        result.Current.Should().NotBeNull();
        result.Current!.Env.Should().NotBeNull();
        result.Current.Env!["KEY1"].Should().Be("user1");
        result.Current.Env["KEY2"].Should().Be("project2"); // 项目覆盖用户
        result.Current.Env["KEY3"].Should().Be("project3");
    }

    #endregion

    #region 场景1b: 路径解析一致性（JCC_SETTINGS_FILE_NAME 三层统一生效）

    /// <summary>
    /// Bug1 回归：项目级/本地级路径硬编码 "settings.json"/"settings.local.json" 字面量，
    /// 用户级却走 AppDataConstants.SettingsFileName（支持 JCC_SETTINGS_FILE_NAME 覆盖）
    /// → 同一覆盖机制三层行为分裂。期望三层一致应用覆盖文件名（local 为派生名）。
    /// </summary>
    [Fact]
    public void Given_覆盖settings文件名_When_解析三层路径_Then_三层一致应用覆盖文件名() {
        // Given: JCC_SETTINGS_FILE_NAME 覆盖为 my-settings.json
        _envScope.Add(JccEnvVarEnumConstants.SettingsFileName, "my-settings.json");
        AppDataConstants.Paths = AppDataPaths.FromEnvironment();

        try {
            // When: 解析三层路径
            var userPath = SettingsLoader.GetUserSettingsPath();
            var projectPath = SettingsLoader.GetProjectSettingsPath(_tempDir);
            var localPath = SettingsLoader.GetLocalSettingsPath(_tempDir);

            // Then: 三层文件名一致应用覆盖（local 派生自 settings 文件名，对齐 settings.local.json 命名规则）
            userPath.Should().Be(Path.Combine(_userAppDataDir, "my-settings.json"));
            projectPath.Should().Be(Path.Combine(_tempDir, ".jcc", "my-settings.json"));
            localPath.Should().Be(Path.Combine(_tempDir, ".jcc", "my-settings.local.json"));
        } finally {
            // 还原文件名（Dispose 会重建 Paths，此处防御性还原避免同类后续测试读到残留）
            AppDataConstants.SettingsFileName = "settings.json";
        }
    }

    #endregion

    #region 场景2: 无配置文件时返回默认值

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_无任何配置文件_When_加载全部_Then_返回空SettingsJson() {
        // Given: 无配置文件

        // When
        var result = await SettingsLoader.LoadAllSourcesAsync(_fs, projectDir: _tempDir).ConfigureAwait(true);

        // Then: Hub 模式下无本地配置文件时返回空 SettingsJson（供应商配置由 Hub 管理）
        result.Should().NotBeNull();
        result.Vendor.Should().BeNullOrEmpty();
    }

    #endregion

    #region 场景3: 损坏文件不影响其他来源

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_用户设置损坏_项目设置正常_When_加载全部_Then_项目设置仍可用() {
        // Given: 用户设置损坏
        var userPath = GetUserSettingsPath();
        var dir = Path.GetDirectoryName(userPath);
        if (!string.IsNullOrEmpty(dir)) _fs.CreateDirectory(dir);
        await _fs.WriteAllTextAsync(userPath, "{ invalid json }").ConfigureAwait(true);
        var projectSettings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["anthropic"] = new ProfileSettings { Model = DefaultAnthropicModelId },
            },
            Current = new CurrentSettings { Profile = "anthropic" },
        };
        await WriteProjectSettingsAsync(projectSettings).ConfigureAwait(true);

        // When
        var result = await SettingsLoader.LoadAllSourcesAsync(_fs, projectDir: _tempDir).ConfigureAwait(true);

        // Then: 项目设置仍可用
        result.Current.Should().NotBeNull();
        result.Current!.Profile.Should().Be("anthropic");
        result.TryGetActiveProfile(out var activeProfile).Should().BeTrue();
        var resolvedProfile = activeProfile ?? throw new InvalidOperationException("激活预设应存在");
        resolvedProfile.Model.Should().Be(DefaultAnthropicModelId);
    }

    #endregion

    #region 场景4: 保存到指定来源

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_保存到UserSettings_When_重新加载_Then_数据一致() {
        // Given
        var settings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["openai"] = new ProfileSettings { Model = DefaultOpenAiModelId },
            },
            Current = new CurrentSettings { Profile = "openai", FastMode = true },
        };

        // When: 保存到用户设置
        await SettingsLoader.SaveSettingsAsync(_fs, SettingSource.UserSettings, settings, cancellationToken: CancellationToken.None).ConfigureAwait(true);

        // Then: 重新加载能读到
        var loaded = await SettingsLoader.LoadUserSettingsAsync(_fs).ConfigureAwait(true);
        loaded.Should().NotBeNull();
        loaded!.Current.Should().NotBeNull();
        loaded.Current!.Profile.Should().Be("openai");
        loaded.Current.FastMode.Should().BeTrue();
        loaded.TryGetActiveProfile(out var activeProfile).Should().BeTrue();
        var resolvedProfile = activeProfile ?? throw new InvalidOperationException("激活预设应存在");
        resolvedProfile.Model.Should().Be(DefaultOpenAiModelId);
    }

    #endregion

    #region 场景5: 权限数组拼接去重

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_用户权限和项目权限_When_加载全部_Then_权限数组拼接去重() {
        // Given
        var userSettings = new SettingsJson {
            Current = new CurrentSettings {
                Permissions = new PermissionsSettings { Allow = ["Bash(npm test)"], Deny = ["Bash(rm)"] },
            },
        };
        var projectSettings = new SettingsJson {
            Current = new CurrentSettings {
                Permissions = new PermissionsSettings { Allow = ["ReadFile"], DefaultMode = "autoAccept" },
            },
        };

        await WriteSettingsAsync(GetUserSettingsPath(), userSettings).ConfigureAwait(true);
        await WriteProjectSettingsAsync(projectSettings).ConfigureAwait(true);

        // When
        var result = await SettingsLoader.LoadAllSourcesAsync(_fs, projectDir: _tempDir).ConfigureAwait(true);

        // Then: 数组拼接
        result.Current.Should().NotBeNull();
        result.Current!.Permissions.Should().NotBeNull();
        result.Current.Permissions!.Allow.Should().Contain("Bash(npm test)");
        result.Current.Permissions.Allow.Should().Contain("ReadFile");
        result.Current.Permissions.DefaultMode.Should().Be("autoAccept");
    }

    #endregion

    #region 场景6: 空文件自动创建默认骨架

    /// <summary>
    /// 用户 settings.json 存在但为空(0字节) → 自动写入默认骨架并返回
    /// 骨架含所有5个供应商的预设入口点,models 数组留空由 AutoFetchModels 填充
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task Given_用户设置文件为空_When_加载用户设置_Then_返回null() {
        // Given: 用户设置文件存在但为空(0字节)
        var userPath = GetUserSettingsPath();
        var dir = Path.GetDirectoryName(userPath);
        if (!string.IsNullOrEmpty(dir)) _fs.CreateDirectory(dir);
        await _fs.WriteAllTextAsync(userPath, "").ConfigureAwait(true);
        _fs.GetFileLength(userPath).Should().Be(0);

        // When
        var result = await SettingsLoader.LoadUserSettingsAsync(_fs).ConfigureAwait(true);

        // Then: Hub 模式下不再自动创建骨架，空文件返回 null
        result.Should().BeNull();
    }

    #endregion

    #region 场景7: 默认骨架含 Actor 配置

    #endregion

    #region 场景8: 默认骨架含 SearchProviders 配置

    /// <summary>
    /// BuildDefaultSettingsJson 生成的极简骨架不含 searchProviders 节点（Hub 模式下搜索供应商配置由 Hub 管理）
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Given_默认骨架_When_解析_Then_不含SearchProviders() {
        var json = SettingsLoader.BuildDefaultSettingsJson();
        var parsed = JsonSerializer.Deserialize<SettingsJson>(json, ConfigJsonContext.Default.SettingsJson);

        parsed.Should().NotBeNull();
        parsed!.SearchProviders.Should().BeNullOrEmpty();
    }

    /// <summary>
    /// SettingsJson.Merge 应正确合并 searchProviders 字典(高优先级覆盖同键)
    /// </summary>
    [Fact]
    public void Given_两层settings_When_合并_Then_searchProviders高优先级覆盖同键() {
        var baseSettings = new SettingsJson {
            SearchProviders = new Dictionary<string, SearchProviderProfileSettings> {
                ["tavily"] = new() { ApiKeyEnvVar = "BASE_KEY", Priority = 100, Enabled = true },
                ["serper"] = new() { ApiKeyEnvVar = "SERPER_API_KEY", Priority = 200, Enabled = true },
            }
        };
        var overrideSettings = new SettingsJson {
            SearchProviders = new Dictionary<string, SearchProviderProfileSettings> {
                ["tavily"] = new() { ApiKeyEnvVar = "OVERRIDE_KEY", Priority = 150, Enabled = false },
                ["brave"] = new() { ApiKeyEnvVar = "BRAVE_API_KEY", Priority = 300, Enabled = true },
            }
        };

        var merged = SettingsJson.Merge(baseSettings, overrideSettings);

        merged.SearchProviders.Count.Should().Be(3);
        merged.SearchProviders["tavily"].ApiKeyEnvVar.Should().Be("OVERRIDE_KEY");
        merged.SearchProviders["tavily"].Priority.Should().Be(150);
        merged.SearchProviders["tavily"].Enabled.Should().BeFalse();
        merged.SearchProviders["serper"].Priority.Should().Be(200);
        merged.SearchProviders["brave"].Priority.Should().Be(300);
    }

    #endregion

    #region 辅助方法

    private string GetUserSettingsPath() => SettingsLoader.GetUserSettingsPath();

    private async Task WriteSettingsAsync(string path, SettingsJson settings) {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) {
            // Windows 并行测试时偶发 UnauthorizedAccessException(目录刚被前一个测试清理),
            // 增加重试机制,确保临时目录稳定创建
            const int maxRetries = 3;
            for (var i = 0; i < maxRetries; i++) {
                try {
                    if (!_fs.DirectoryExists(dir))
                        _fs.CreateDirectory(dir);
                    break;
                } catch (UnauthorizedAccessException) when (i < maxRetries - 1) {
                    await Task.Delay(50).ConfigureAwait(true);
                }
            }
        }
        var json = JsonSerializer.Serialize(settings, ConfigIndentedJsonContext.Default.SettingsJson);
        await _fs.WriteAllText(path, json);
    }

    private async Task WriteProjectSettingsAsync(SettingsJson settings) {
        var path = Path.Combine(_projectAppDataDir, "settings.json");
        await WriteSettingsAsync(path, settings).ConfigureAwait(true);
    }

    private async Task WriteLocalSettingsAsync(SettingsJson settings) {
        var path = Path.Combine(_projectAppDataDir, "settings.local.json");
        await WriteSettingsAsync(path, settings).ConfigureAwait(true);
    }

    #endregion

    #region P6: providers_llm/ 子文件夹物理拆分

    [Fact]
    public async Task P6_LoadVendorSubConfigs_从子文件夹加载供应商配置和模型() {
        var vendorsDir = Path.Combine(_userAppDataDir, "providers_llm", "openai");
        _fs.CreateDirectory(vendorsDir);

        var configJson = """{"provider":"openai","protocol":"openai-compatible","model":"test-model","endpoint":"https://api.openai.com/v1","apiKeyEnvVar":"OPENAI_API_KEY","modelsEndpoint":"models"}""";
        await _fs.WriteAllText(Path.Combine(vendorsDir, "config.json"), configJson);

        var modelsJson = """{"models":[{"id":"test-model","displayName":"GPT-4o","contextWindow":128000}]}""";
        await _fs.WriteAllText(Path.Combine(vendorsDir, "models.json"), modelsJson);

        var result = await SettingsLoader.LoadVendorSubConfigsAsync(_fs, _userAppDataDir, CancellationToken.None);

        result.Should().ContainKey("openai");
        var openai = result["openai"];
        openai.Provider.Should().Be("openai");
        openai.Endpoint.Should().Be("https://api.openai.com/v1");
        openai.Models.Should().HaveCount(1);
        openai.Models[0].Id.Should().Be("test-model");
        openai.Models[0].ContextWindow.Should().Be(128000);
    }

    [Fact]
    public async Task P6_LoadVendorSubConfigs_无vendors目录_返回空字典() {
        var result = await SettingsLoader.LoadVendorSubConfigsAsync(_fs, _userAppDataDir, CancellationToken.None);
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task P6_LoadVendorSubConfigs_只有config无models_Models为空() {
        var vendorsDir = Path.Combine(_userAppDataDir, "providers_llm", "anthropic");
        _fs.CreateDirectory(vendorsDir);

        var configJson = """{"provider":"anthropic","protocol":"anthropic","model":"claude-sonnet-4-5"}""";
        await _fs.WriteAllText(Path.Combine(vendorsDir, "config.json"), configJson);

        var result = await SettingsLoader.LoadVendorSubConfigsAsync(_fs, _userAppDataDir, CancellationToken.None);

        result.Should().ContainKey("anthropic");
        result["anthropic"].Models.Should().BeEmpty();
    }

    [Fact]
    public async Task P6b_LoadUserSettingsAsync_子文件覆盖settingsJson内联() {
        // Given: settings.json 含 vendor.openai 内联 + providers_llm/openai/config.json 子文件(不同 endpoint)
        var userSettings = new SettingsJson {
            Vendor = new Dictionary<string, ProfileSettings> {
                ["openai"] = new ProfileSettings { Provider = "openai", Endpoint = "https://inline-endpoint" },
            },
        };
        await WriteSettingsAsync(GetUserSettingsPath(), userSettings);

        var vendorsDir = Path.Combine(_userAppDataDir, "providers_llm", "openai");
        _fs.CreateDirectory(vendorsDir);
        var subConfigJson = """{"provider":"openai","endpoint":"https://subfile-endpoint","apiKeyEnvVar":"OPENAI_API_KEY"}""";
        await _fs.WriteAllText(Path.Combine(vendorsDir, "config.json"), subConfigJson);

        // When: 加载用户设置
        var result = await SettingsLoader.LoadUserSettingsAsync(_fs, CancellationToken.None);

        // Then: 子文件 endpoint 覆盖内联
        result.Should().NotBeNull();
        result?.Vendor.Should().ContainKey("openai");
        result?.Vendor["openai"].Endpoint.Should().Be("https://subfile-endpoint");
    }

    #endregion

    #region P7: current/ 子文件物理拆分

    [Fact]
    public async Task P7_LoadCurrentSubConfigs_多子文件合并成CurrentSettings() {
        var currentDir = Path.Combine(_userAppDataDir, "current");
        _fs.CreateDirectory(currentDir);

        var uiJson = """{"theme":"dark","editorMode":"vim","language":"zh"}""";
        await _fs.WriteAllText(Path.Combine(currentDir, "ui.json"), uiJson);

        var inferenceJson = """{"effortLevel":"high","fastMode":true}""";
        await _fs.WriteAllText(Path.Combine(currentDir, "inference.json"), inferenceJson);

        var result = await SettingsLoader.LoadCurrentSubConfigsAsync(_fs, _userAppDataDir, CancellationToken.None);

        result.Should().NotBeNull();
        result?.Theme.Should().Be("dark");
        result?.EditorMode.Should().Be("vim");
        result?.Language.Should().Be("zh");
        result?.EffortLevel.Should().Be("high");
        result?.FastMode.Should().BeTrue();
    }

    [Fact]
    public async Task P7_LoadCurrentSubConfigs_无current目录_返回null() {
        var result = await SettingsLoader.LoadCurrentSubConfigsAsync(_fs, _userAppDataDir, CancellationToken.None);
        result.Should().BeNull();
    }

    [Fact]
    public async Task P7b_LoadUserSettingsAsync_current子文件覆盖settingsJson内联() {
        var userSettings = new SettingsJson {
            Current = new CurrentSettings { Theme = "light", Profile = "openai" },
        };
        await WriteSettingsAsync(GetUserSettingsPath(), userSettings);

        var currentDir = Path.Combine(_userAppDataDir, "current");
        _fs.CreateDirectory(currentDir);
        var uiJson = """{"theme":"dark"}""";
        await _fs.WriteAllText(Path.Combine(currentDir, "ui.json"), uiJson);

        var result = await SettingsLoader.LoadUserSettingsAsync(_fs, CancellationToken.None);

        result.Should().NotBeNull();
        result?.Current?.Theme.Should().Be("dark");
        result?.Current?.Profile.Should().Be("openai");
    }

    #endregion

    #region P8: BuildDefaultConfigTreeAsync 树状骨架生成

    [Fact]
    public async Task P8_BuildDefaultConfigTreeAsync_生成current目录10子文件() {
        var baseDir = $"/test/p8_current_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        await SettingsLoader.BuildDefaultConfigTreeAsync(_fs, baseDir, CancellationToken.None);

        var currentDir = Path.Combine(baseDir, "current");
        _fs.DirectoryExists(currentDir).Should().BeTrue("应生成 current/ 目录");
        var expectedFiles = new[] {
            "ui.yml", "inference.yml", "behavior.yml", "security.yml",
            "mcp.yml", "plugins.yml", "subagent.yml", "tools.yml",
            "worktree.yml", "runtime.yml"
        };
        foreach (var fileName in expectedFiles) {
            _fs.FileExists(Path.Combine(currentDir, fileName)).Should().BeTrue(
                $"current/{fileName} 应存在");
        }
    }

    [Fact]
    public async Task P8_BuildDefaultConfigTreeAsync_不生成providers_llm目录() {
        var baseDir = $"/test/p8_no_vendors_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        await SettingsLoader.BuildDefaultConfigTreeAsync(_fs, baseDir, CancellationToken.None);

        var vendorsDir = Path.Combine(baseDir, "providers_llm");
        _fs.DirectoryExists(vendorsDir).Should().BeFalse("Hub 模式下不应生成 providers_llm/ 目录");
    }

    [Fact]
    public async Task P8_BuildDefaultConfigTreeAsync_不生成providers_search目录() {
        var baseDir = $"/test/p8_no_search_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        await SettingsLoader.BuildDefaultConfigTreeAsync(_fs, baseDir, CancellationToken.None);

        var searchDir = Path.Combine(baseDir, "providers_search");
        _fs.DirectoryExists(searchDir).Should().BeFalse("Hub 模式下不应生成 providers_search/ 目录");
    }

    [Fact]
    public async Task P8_BuildDefaultConfigTreeAsync_settingsJson极简不含Vendor内联() {
        var baseDir = $"/test/p8_minimal_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        await SettingsLoader.BuildDefaultConfigTreeAsync(_fs, baseDir, CancellationToken.None);

        var settingsPath = Path.Combine(baseDir, "settings.json");
        _fs.FileExists(settingsPath).Should().BeTrue("settings.json 应存在");
        var settingsContent = await _fs.ReadAllText(settingsPath);

        settingsContent.Should().Contain("autoFetchModels", "极简 settings.json 应含 autoFetchModels 全局开关");
        settingsContent.Should().Contain("profile", "极简 settings.json 应含 current.profile 指针");
        settingsContent.Should().NotContain("\"vendor\":", "极简 settings.json 不应内联 vendor 节点（Hub 模式下由 Hub 管理）");
        settingsContent.Should().NotContain("\"searchProviders\":", "极简 settings.json 不应内联 searchProviders 节点（Hub 模式下由 Hub 管理）");
    }

    [Fact]
    public async Task P8_BuildDefaultConfigTreeAsync_加载侧合并后等价于单文件骨架() {
        var baseDir = $"/test/p8_roundtrip_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        await SettingsLoader.BuildDefaultConfigTreeAsync(_fs, baseDir, CancellationToken.None);

        var treeSettings = await SettingsLoader.LoadUserSettingsFromDirAsync(_fs, baseDir, CancellationToken.None);
        treeSettings.Should().NotBeNull();
        var settings = treeSettings ?? throw new InvalidOperationException("unreachable");
        settings.Current?.Profile.Should().NotBeNullOrEmpty();
        settings.Current?.SubAgentLiveness.Should().NotBeNull("subagent.json 应含 subAgentLiveness 配置");
    }

    #endregion

    #region P9: BuildHubDrivenConfigTreeAsync Hub 驱动配置树生成

    [Fact]
    public async Task P9_BuildHubDrivenConfigTreeAsync_生成settingsJson和current目录() {
        var baseDir = $"/test/p9_basic_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        var hubConfig = CreateSampleHubConfig();
        await SettingsLoader.BuildHubDrivenConfigTreeAsync(_fs, baseDir, hubConfig, CancellationToken.None);

        var settingsPath = Path.Combine(baseDir, "settings.json");
        _fs.FileExists(settingsPath).Should().BeTrue("settings.json 应存在");

        var currentDir = Path.Combine(baseDir, "current");
        _fs.DirectoryExists(currentDir).Should().BeTrue("应生成 current/ 目录");
    }

    [Fact]
    public async Task P9_BuildHubDrivenConfigTreeAsync_settingsJson含供应商配置() {
        var baseDir = $"/test/p9_vendor_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        var hubConfig = CreateSampleHubConfig();
        await SettingsLoader.BuildHubDrivenConfigTreeAsync(_fs, baseDir, hubConfig, CancellationToken.None);

        var settingsPath = Path.Combine(baseDir, "settings.json");
        var settingsContent = await _fs.ReadAllText(settingsPath);

        settingsContent.Should().Contain("test-provider", "settings.json 应含供应商配置");
        settingsContent.Should().Contain("autoFetchModels", "settings.json 应含 autoFetchModels");
        settingsContent.Should().Contain("profile", "settings.json 应含 current.profile 指针");
    }

    [Fact]
    public async Task P9_BuildHubDrivenConfigTreeAsync_不生成providers_llm目录() {
        var baseDir = $"/test/p9_no_vendors_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        var hubConfig = CreateSampleHubConfig();
        await SettingsLoader.BuildHubDrivenConfigTreeAsync(_fs, baseDir, hubConfig, CancellationToken.None);

        var vendorsDir = Path.Combine(baseDir, "providers_llm");
        _fs.DirectoryExists(vendorsDir).Should().BeFalse("不应生成 providers_llm/ 目录");
    }

    [Fact]
    public async Task P9_BuildHubDrivenConfigTreeAsync_加载侧合并后含供应商和UI配置() {
        var baseDir = $"/test/p9_roundtrip_{Guid.NewGuid():N}";
        _fs.CreateDirectory(baseDir);

        var hubConfig = CreateSampleHubConfig();
        await SettingsLoader.BuildHubDrivenConfigTreeAsync(_fs, baseDir, hubConfig, CancellationToken.None);

        var treeSettings = await SettingsLoader.LoadUserSettingsFromDirAsync(_fs, baseDir, CancellationToken.None);
        treeSettings.Should().NotBeNull();
        var settings = treeSettings ?? throw new InvalidOperationException("unreachable");
        settings.Current?.Profile.Should().Be("test-provider", "current.profile 应来自 Hub 配置");
        settings.Vendor.Should().NotBeEmpty("vendor 配置应来自 Hub");
        settings.Vendor.Should().ContainKey("test-provider");
        settings.AutoFetchModels.Should().BeTrue("autoFetchModels 应为 true");
    }

    #region P9b: --settings flag 来源 fail-fast

    [Fact]
    public async Task FlagSettings_InlineJson_Parses() {
        var result = await SettingsLoader.LoadFlagSettingsAsync(
            _fs, """{"current":{"sandbox":{"enabled":true}}}""").ConfigureAwait(true);

        var parsed = result ?? throw new InvalidOperationException("flag settings 应解析成功");
        var current = parsed.Current ?? throw new InvalidOperationException("current 应存在");
        var sandbox = current.Sandbox ?? throw new InvalidOperationException("sandbox 应存在");
        sandbox.Enabled.Should().BeTrue();
    }

    /// <summary>
    /// 回归：内联 JSON 曾只认 { 开头，传数组被当成文件路径，误报「Settings file not found」，
    /// 用户照提示去找一个根本不存在的文件。根类型不对应归入「Invalid JSON」这一类。
    /// </summary>
    [Fact]
    public async Task FlagSettings_InlineArray_ReportsInvalidJson_NotMissingFile() {
        var act = () => SettingsLoader.LoadFlagSettingsAsync(_fs, "[1,2,3]");

        await act.Should().ThrowAsync<ConfigurationException>().WithMessage("*Invalid JSON provided to --settings*");
    }

    [Fact]
    public async Task FlagSettings_MissingFile_Throws() {
        var missing = Path.Combine(_tempDir, "missing-flag-settings.json");

        var act = () => SettingsLoader.LoadFlagSettingsAsync(_fs, missing);

        await act.Should().ThrowAsync<ConfigurationException>().WithMessage("*not found*");
    }

    [Fact]
    public async Task FlagSettings_InvalidInlineJson_Throws() {
        var act = () => SettingsLoader.LoadFlagSettingsAsync(_fs, "{\"current\":");

        await act.Should().ThrowAsync<ConfigurationException>().WithMessage("*Invalid JSON*");
    }

    [Fact]
    public async Task LoadAllSources_FlagSettingsMissing_Propagates() {
        var missing = Path.Combine(_tempDir, "missing-flag-settings.json");

        var act = () => SettingsLoader.LoadAllSourcesAsync(
            _fs, projectDir: _tempDir, flagSettingsSource: missing);

        await act.Should().ThrowAsync<ConfigurationException>().WithMessage("*not found*");
    }

    #endregion

    private static HubConfigDefaultResponse CreateSampleHubConfig() {
        return new HubConfigDefaultResponse {
            CurrentProfile = "test-provider",
            Vendor = new Dictionary<string, VendorConfigEntry>(StringComparer.OrdinalIgnoreCase) {
                ["test-provider"] = new VendorConfigEntry {
                    Provider = "test-provider",
                    Protocol = "openai-compatible",
                    Endpoint = "https://api.test-provider.com",
                    ApiKeyEnvVar = "TEST_PROVIDER_API_KEY",
                    Model = "test-model",
                    Models = [
                        new VendorModelEntry {
                            Id = "test-model",
                            DisplayName = "Test Model",
                            ContextWindow = 8192,
                        },
                    ],
                },
            },
        };
    }

    #endregion
}
#pragma warning restore JCC3010, JCC3011, JCC3012