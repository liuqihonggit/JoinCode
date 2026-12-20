namespace Core.Tests.Configuration.Yaml;

/// <summary>
/// 配置 yml 化的一次性迁移测试（ADR 0176 P2）— 真实文件系统往返：
/// 旧 <c>settings.json</c> 在首次读取时迁移成 <c>settings.yml</c>，旧文件保留；
/// 写入一律落 YAML。
/// </summary>
public sealed class ConfigFileFormatMigrationTests : IDisposable {
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jcc-yaml-" + Guid.NewGuid().ToString("N"));
    private readonly IFileSystem _fs = new PhysicalFileSystem();
    private bool _disposed;

    /// <summary>创建隔离目录。</summary>
    public ConfigFileFormatMigrationTests() {
        _fs.CreateDirectory(_dir);
    }

    /// <inheritdoc />
    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        try {
            if (_fs.DirectoryExists(_dir)) {
                _fs.DeleteDirectory(_dir, recursive: true);
            }
        } catch (IOException ex) {
            System.Diagnostics.Debug.WriteLine($"[ConfigFileFormatMigrationTests] 清理临时目录失败: {ex.Message}");
        }
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ReadAsync_LegacyJson_MigratesToYaml_AndKeepsLegacyFile() {
        var yamlPath = Path.Combine(_dir, "settings.yml");
        var legacyPath = Path.Combine(_dir, "settings.json");
        await _fs.WriteAllTextAsync(legacyPath, """{"current":{"profile":"p1","language":"zh"}}""");

        var settings = await ConfigFileFormat.ReadAsync(
            _fs,
            yamlPath,
            json => RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson),
            cancellationToken: CancellationToken.None);

        settings?.Current?.Profile.Should().Be("p1", "迁移窗口内必须继续读到旧 json 的配置");
        _fs.FileExists(yamlPath).Should().BeTrue("首次读取后应生成 settings.yml");
        _fs.FileExists(legacyPath).Should().BeFalse("DSG070：迁移成功后旧 json 移入 .legacy 归档，主路径不再留双份");
        var legacyRoot = Path.Combine(_dir, ".legacy");
        _fs.DirectoryExists(legacyRoot).Should().BeTrue("旧 json 应移入 .legacy 归档目录");
        _fs.GetFiles(legacyRoot, "settings.json", SearchOption.AllDirectories)
            .Should().ContainSingle("旧 json 仍保留在归档目录，可回滚");
        (await _fs.ReadAllTextAsync(yamlPath, CancellationToken.None)).Should().Contain("profile: p1");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task WriteAsync_WritesYaml_AndReadsBackToSameDto() {
        var path = Path.Combine(_dir, "settings.yml");
        var settings = new SettingsJson {
            Current = new CurrentSettings { Profile = "p1", Language = "zh" },
            AutoFetchModels = false,
        };

        await ConfigFileFormat.WriteAsync(
            _fs,
            path,
            RelaxedJsonSerializer.SerializeIndented(settings, ConfigIndentedJsonContext.Default),
            CancellationToken.None);

        var text = await _fs.ReadAllTextAsync(path, CancellationToken.None);
        text.Should().Contain("profile: p1", "用户可见格式必须是 YAML");
        text.Should().NotContain("\"profile\"", "不应把 JSON 直接写进用户配置文件");

        var roundTrip = await ConfigFileFormat.ReadAsync(
            _fs,
            path,
            json => RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson),
            cancellationToken: CancellationToken.None);
        roundTrip.Should().NotBeNull();
        roundTrip?.Current?.Profile.Should().Be("p1");
        roundTrip?.AutoFetchModels.Should().BeFalse();
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ReadAsync_BrokenYaml_DoesNotOverwriteOrThrowOutOfLoad() {
        var yamlPath = Path.Combine(_dir, "settings.yml");
        await _fs.WriteAllTextAsync(yamlPath, "current: [1, 2\n");

        var settings = await ConfigFileFormat.ReadAsync(
            _fs,
            yamlPath,
            json => RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson),
            cancellationToken: CancellationToken.None);

        settings.Should().BeNull("损坏的单个源按既有契约跳过，不阻断其它配置源");
        (await _fs.ReadAllTextAsync(yamlPath, CancellationToken.None)).Should().Be("current: [1, 2\n",
            "损坏文件不得被自动改写成别的内容");
    }
}
