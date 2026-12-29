namespace JoinCode.Gui.Tests.WebHost;

/// <summary>
/// 通用用户配置中心 RPC 与注入（ADR 0262）：目录与 TUI 同源、写后重读、两级开关二值分支。
/// </summary>
public sealed class DshConfigCenterTests : IDisposable {
    private static readonly string AppDataFolder = Path.Combine(Path.GetTempPath(), "jcc_gui_config_center_test", ".jcc");
    private static readonly AppDataPaths Paths = AppDataPaths.CreateForTest(appDataFolder: AppDataFolder);
    private static readonly JsonElement EmptyArgs = System.Text.Json.JsonDocument.Parse("{}").RootElement.Clone();
    private readonly AppDataPaths _previousPaths = AppDataConstants.Paths;

    /// <summary>共享配置服务读写的根由 AppDataConstants.Paths 决定，测试期间隔离到临时目录。</summary>
    public DshConfigCenterTests() {
        AppDataConstants.Paths = Paths;
    }

    public void Dispose() => AppDataConstants.Paths = _previousPaths;

    private static (DshHostServices Services, DshRpcDispatcher Dispatcher) CreateHost(IFileSystem fs) {
        var services = new DshHostServices(fs, "/test/dsh-workspaces.json", "/test/dsh_journal", appDataPaths: Paths);
        return (services, new DshRpcDispatcher(services));
    }

    [Fact]
    public async Task Catalog_Should_ExposePublicKeysAndRealSettingsFile() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher) = CreateHost(fs);

        var result = await dispatcher.HandleAsync("config/catalog", EmptyArgs, CancellationToken.None);
        result.Ok.Should().BeTrue(result.Error?.Message);
        var view = JsonSerializer.Deserialize(result.Value.GetValueOrDefault(), DshJsonContext.Default.DshConfigCatalogView)
            ?? throw new InvalidOperationException("缺少 catalog 视图");
        view.Enabled.Should().BeTrue();
        view.OpenDocumentEnabled.Should().BeTrue();
        view.FilePath.Should().Be(AppDataConstants.Paths.SettingsFilePath);
        view.Entries.Should().HaveCount(JoinCode.Abstractions.Configuration.Settings.ConfigKeyRegistry.PublicKeys.Count());
        view.Entries.Should().OnlyContain(entry => entry.FilePath == Paths.SettingsFilePath);
        view.Entries.Single(entry => entry.Key == "theme").FieldPath.Should().Be("current.theme");
    }

    [Fact]
    public async Task SetAndRemove_Should_PersistAndReadBackThroughSharedService() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher) = CreateHost(fs);
        var empty = EmptyArgs;

        var set = await dispatcher.HandleAsync("config/set",
            JsonSerializer.SerializeToElement(new DshConfigKeyArgs { Key = "theme", Value = "LIGHT" }, DshJsonContext.Default.DshConfigKeyArgs),
            CancellationToken.None);
        set.Ok.Should().BeTrue(set.Error?.Message);
        var persisted = await ConfigLoader.LoadSettingFromSettingsJsonAsync("theme", fs, CancellationToken.None);
        persisted.Should().Be("light");

        var remove = await dispatcher.HandleAsync("config/remove",
            JsonSerializer.SerializeToElement(new DshConfigKeyArgs { Key = "theme" }, DshJsonContext.Default.DshConfigKeyArgs),
            CancellationToken.None);
        remove.Ok.Should().BeTrue(remove.Error?.Message);
        (await ConfigLoader.LoadSettingFromSettingsJsonAsync("theme", fs, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Set_InvalidValue_Should_BeRejected() {
        await using var fs = new InMemoryFileSystem();
        var (_, dispatcher) = CreateHost(fs);

        var set = await dispatcher.HandleAsync("config/set",
            JsonSerializer.SerializeToElement(new DshConfigKeyArgs { Key = "theme", Value = "ultra" }, DshJsonContext.Default.DshConfigKeyArgs),
            CancellationToken.None);

        set.Ok.Should().BeFalse();
        set.Error?.Code.Should().Be("config/rejected");
        set.Error?.Message.Should().Contain("可选:");
        (await ConfigLoader.LoadSettingFromSettingsJsonAsync("theme", fs, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task DisabledFlag_Should_RejectAllConfigRpcs() {
        var previous = Environment.GetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER");
        Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER", "false");
        try {
            await using var fs = new InMemoryFileSystem();
            var (_, dispatcher) = CreateHost(fs);

            foreach (var method in new[] { "config/catalog", "config/set", "config/remove", "config/openDocument" }) {
                var result = await dispatcher.HandleAsync(method, EmptyArgs, CancellationToken.None);
                result.Ok.Should().BeFalse(method);
                result.Error?.Code.Should().Be("config/disabled", method);
            }
        } finally {
            Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER", previous);
        }
    }

    [Fact]
    public async Task OpenDocumentChildSwitchOff_Should_ReturnOpenDisabled() {
        var previous = Environment.GetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT");
        Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT", "false");
        try {
            await using var fs = new InMemoryFileSystem();
            var (_, dispatcher) = CreateHost(fs);
            var empty = EmptyArgs;

            var catalog = await dispatcher.HandleAsync("config/catalog", empty, CancellationToken.None);
            catalog.Ok.Should().BeTrue(catalog.Error?.Message);
            var view = JsonSerializer.Deserialize(catalog.Value.GetValueOrDefault(), DshJsonContext.Default.DshConfigCatalogView)
                ?? throw new InvalidOperationException("缺少 catalog 视图");
            view.OpenDocumentEnabled.Should().BeFalse();

            var open = await dispatcher.HandleAsync("config/openDocument", empty, CancellationToken.None);
            open.Ok.Should().BeFalse();
            open.Error?.Code.Should().Be("config/open-disabled");
        } finally {
            Environment.SetEnvironmentVariable("JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT", previous);
        }
    }

    [Fact]
    public void Injection_Should_BeIdempotentAndBootstrapToggleOnLoad() {
        var first = DshWebHost.InjectConfigCenterUi(System.Text.Encoding.UTF8.GetBytes("<html><body></body></html>"));
        var text = System.Text.Encoding.UTF8.GetString(first);
        text.Should().Contain(DshConfigCenterUi.InjectionMarker);
        DshWebHost.InjectConfigCenterUi(first).Should().BeEquivalentTo(first);

        DshConfigCenterUi.Script.Should().Contain("DOMContentLoaded");
        DshConfigCenterUi.Script.Should().Contain("right:190px");
    }
}
