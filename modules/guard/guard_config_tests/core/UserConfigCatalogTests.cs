namespace JoinCode.Tests.Guard;

/// <summary>
/// 通用用户配置中心共享目录（ADR 0262）：公开键目录、选项与布尔归一、写后重读与恢复默认。
/// </summary>
public class UserConfigCatalogTests : IDisposable {
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "jcc_user_config_catalog_test", ".jcc");
    private static readonly AppDataPaths Paths = AppDataPaths.CreateForTest(appDataFolder: Root);
    private readonly AppDataPaths _previousPaths = AppDataConstants.Paths;

    /// <summary>共享配置服务读写路径取自 AppDataConstants.Paths，测试期间隔离到临时目录。</summary>
    public UserConfigCatalogTests() {
        AppDataConstants.Paths = Paths;
    }

    public void Dispose() => AppDataConstants.Paths = _previousPaths;

    private static (UserConfigCatalog Catalog, ConfigurationService Config) Arrange() {
        var fs = new InMemoryFileSystem();
        var config = new ConfigurationService(fs);
        return (new UserConfigCatalog(config, Paths), config);
    }

    [Fact]
    public async Task Describe_Should_ListPublicKeysWithRealPathAndFieldPath() {
        var (catalog, _) = Arrange();

        var entries = await catalog.DescribeAsync(CancellationToken.None);

        entries.Should().HaveCount(JoinCode.Abstractions.Configuration.Settings.ConfigKeyRegistry.PublicKeys.Count());
        entries.Select(e => e.Key).Should().OnlyHaveUniqueItems();
        entries.Should().OnlyContain(e => e.FilePath == Paths.SettingsFilePath);
        entries.Single(e => e.Key == "theme").FieldPath.Should().Be("current.theme");
        entries.Single(e => e.Key == "permissions.defaultMode").FieldPath.Should().Be("current.permissions.defaultMode");
    }

    [Fact]
    public async Task Set_Should_CanonicalizeOptionAndPersistToSettings() {
        var (catalog, config) = Arrange();

        var result = await catalog.SetAsync("theme", "LIGHT", CancellationToken.None);

        result.Ok.Should().BeTrue();
        result.Message.Should().Contain("theme = light");
        (await config.GetAsync("theme", CancellationToken.None)).Should().Be("light");
        var entry = (await catalog.DescribeAsync(CancellationToken.None)).Single(e => e.Key == "theme");
        entry.CurrentValue.Should().Be("light");
        entry.FieldPath.Should().Be("current.theme");
    }

    [Fact]
    public async Task Set_InvalidOption_Should_RejectWithoutWrite() {
        var (catalog, config) = Arrange();

        var result = await catalog.SetAsync("theme", "ultra-bright", CancellationToken.None);

        result.Ok.Should().BeFalse();
        result.Message.Should().Contain("可选:");
        (await config.GetAsync("theme", CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task TryValidate_Boolean_Should_CanonicalizeCase() {
        var ok = UserConfigCatalog.TryValidate("autoCompactEnabled", "FALSE", out var canonical, out var error);

        ok.Should().BeTrue();
        canonical.Should().Be("false");
        error.Should().BeEmpty();
    }

    [Fact]
    public async Task Remove_Should_RestoreDefaultAndBeIdempotent() {
        var (catalog, config) = Arrange();
        (await catalog.SetAsync("theme", "light", CancellationToken.None)).Ok.Should().BeTrue();

        var removed = await catalog.RemoveAsync("theme", CancellationToken.None);
        removed.Ok.Should().BeTrue();
        (await config.GetAsync("theme", CancellationToken.None)).Should().BeNull();

        var again = await catalog.RemoveAsync("theme", CancellationToken.None);
        again.Ok.Should().BeTrue();
        again.Message.Should().Contain("当前未设置");
    }
}
