namespace JoinCode.Gui.Tests.Hosting;

/// <summary>
/// GUI 会话设置落盘契约测试：真实 YAML settings.yml + 真实 ConfigurationService +
/// 隔离 AppData 路径，调用后用生产 SettingsLoader 独立重读核对。
/// <para>守住一类事故：接口返回成功，但宿主自行按 JSON 解析 YAML / 写死用户主目录，
/// 配置根本没落盘（TASK377 修复的 UpdateVendorProfileModelAsync）。</para>
/// </summary>
public class JccChatSessionSettingsPersistenceTests {
    private const string InitialSettingsYaml = """
autoFetchModels: false
current:
  profile: openai
vendor:
  openai:
    protocol: openai-compatible
    endpoint: https://api.openai.com/v1
    model: gpt-4o
""";

    private const string AnthropicDefaultModel = "claude-sonnet-4";

    [Fact]
    public async Task SetModelAsync_ExistingYamlSettings_RoundTripsThroughProductionLoader() {
        await using var fs = new InMemoryFileSystem();
        using var appData = new ScopedAppDataScope();
        await SeedSettingsAsync(fs, appData);

        await using var session = CreateSession(fs, "openai", "gpt-4o");
        await session.SetModelAsync("gpt-4o-mini");

        var raw = await fs.ReadAllTextAsync(appData.SettingsPath);
        raw.TrimStart().Should().NotStartWith("{");
        raw.Should().Contain("current:");

        var reloaded = await SettingsLoader.LoadAllSourcesAsync(fs, projectDir: "/gui_persist_no_project");
        reloaded.Current.Should().NotBeNull();
        reloaded.Current!.Profile.Should().Be("openai");
        reloaded.Vendor["openai"].Model.Should().Be("gpt-4o-mini");
        reloaded.Vendor["openai"].Endpoint.Should().Be("https://api.openai.com/v1");
        reloaded.AutoFetchModels.Should().BeFalse();
    }

    [Fact]
    public async Task SetVendorAsync_ExistingYamlSettings_PersistsProfileAndModelAndPreservesOtherVendors() {
        await using var fs = new InMemoryFileSystem();
        using var appData = new ScopedAppDataScope();
        await SeedSettingsAsync(fs, appData);

        await using var session = CreateSession(fs, "openai", "gpt-4o");
        await session.SetVendorAsync("anthropic");

        var reloaded = await SettingsLoader.LoadAllSourcesAsync(fs, projectDir: "/gui_persist_no_project");
        reloaded.Current.Should().NotBeNull();
        reloaded.Current!.Profile.Should().Be("anthropic");
        reloaded.Vendor.Should().ContainKey("anthropic");
        reloaded.Vendor["anthropic"].Model.Should().Be(AnthropicDefaultModel);
        reloaded.Vendor.Should().ContainKey("openai");
        reloaded.Vendor["openai"].Model.Should().Be("gpt-4o");
    }

    [Fact]
    public async Task SetEffortLevelAsync_ExistingYamlSettings_PersistsEffortAndAutoRemovesIt() {
        await using var fs = new InMemoryFileSystem();
        using var appData = new ScopedAppDataScope();
        await SeedSettingsAsync(fs, appData);

        await using var session = CreateSession(fs, "openai", "gpt-4o");
        await session.SetEffortLevelAsync(EffortLevel.High);

        var afterHigh = await SettingsLoader.LoadAllSourcesAsync(fs, projectDir: "/gui_persist_no_project");
        afterHigh.Current.Should().NotBeNull();
        afterHigh.Current!.EffortLevel.Should().Be("high");
        afterHigh.Current.Profile.Should().Be("openai");

        await session.SetEffortLevelAsync(EffortLevel.Auto);
        var afterAuto = await SettingsLoader.LoadAllSourcesAsync(fs, projectDir: "/gui_persist_no_project");
        afterAuto.Current.Should().NotBeNull();
        afterAuto.Current!.EffortLevel.Should().BeNull();
        afterAuto.Current.Profile.Should().Be("openai");
    }

    [Fact]
    public async Task SetModelAsync_WhenSettingsCannotResolveProfile_ThrowsInsteadOfReportingSuccess() {
        await using var fs = new InMemoryFileSystem();
        using var appData = new ScopedAppDataScope();
        await fs.WriteAllTextAsync(appData.SettingsPath, "current: {}\n");

        await using var session = CreateSession(fs, "openai", "gpt-4o");

        await FluentActions.Awaiting(() => session.SetModelAsync("gpt-4o-mini"))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*model*");
    }

    private static async Task SeedSettingsAsync(InMemoryFileSystem fs, ScopedAppDataScope appData)
        => await fs.WriteAllTextAsync(appData.SettingsPath, InitialSettingsYaml);

    private static JccChatSession CreateSession(InMemoryFileSystem fs, string vendor, string modelId) {
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(fs);
        services.AddSingleton<IConfigurationService, Core.Configuration.ConfigurationService>();
        var provider = services.BuildServiceProvider();
        var config = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = vendor, ModelId = modelId }
        };
        var modelConfigLoader = new ModelConfigLoader();
        modelConfigLoader.ApplyProviders(new Dictionary<string, ModelProviderConfig>(StringComparer.OrdinalIgnoreCase) {
            ["openai"] = new ModelProviderConfig {
                DefaultModelId = "gpt-4o",
                Models = [new ModelItemConfig { Id = "gpt-4o" }, new ModelItemConfig { Id = "gpt-4o-mini" }],
            },
            ["anthropic"] = new ModelProviderConfig {
                DefaultModelId = AnthropicDefaultModel,
                Models = [new ModelItemConfig { Id = AnthropicDefaultModel }],
            },
        });
#nullable disable
        return new JccChatSession(provider, null, config, null, modelConfigLoader);
#nullable enable
    }

    /// <summary>隔离 AppDataConstants.Paths 到内存根，测试结束还原，避免污染同进程其他测试。</summary>
    private sealed class ScopedAppDataScope : IDisposable {
        private readonly AppDataPaths _previous;

        public ScopedAppDataScope() {
            _previous = AppDataConstants.Paths;
            var root = $"/gui_persist_test_{Guid.NewGuid():N}";
            AppDataConstants.Paths = AppDataPaths.CreateForTest(appDataFolder: root);
            SettingsPath = AppDataConstants.Paths.SettingsFilePath;
        }

        public string SettingsPath { get; }

        public void Dispose() => AppDataConstants.Paths = _previous;
    }
}
