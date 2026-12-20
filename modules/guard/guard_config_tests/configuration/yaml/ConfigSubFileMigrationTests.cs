namespace Core.Tests.Configuration.Yaml;

/// <summary>
/// 配置子文件一次性迁移测试（ADR 0176 后续）— 真实文件系统：
/// <c>current/*.json</c>、<c>providers_llm/*/config.json|models.json</c>、<c>providers_search/*/config.json</c>
/// 在首次读取时迁移成 yml，旧 json 保留，合并结果不变。
/// </summary>
public sealed class ConfigSubFileMigrationTests : IDisposable {
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jcc-subyml-" + Guid.NewGuid().ToString("N"));
    private readonly IFileSystem _fs = new PhysicalFileSystem();
    private bool _disposed;

    /// <summary>创建隔离目录结构并写入旧 json 子文件。</summary>
    public ConfigSubFileMigrationTests() {
        _fs.CreateDirectory(_dir);
        _fs.CreateDirectory(Path.Combine(_dir, "current"));
        _fs.CreateDirectory(Path.Combine(_dir, "providers_llm", "openai"));
        _fs.CreateDirectory(Path.Combine(_dir, "providers_search", "tavily"));

        Write("settings.json", """{"current":{"profile":"p1"}}""");
        Write(Path.Combine("current", "ui.json"), """{"theme":"dark"}""");
        Write(Path.Combine("providers_llm", "openai", "config.json"), """{"provider":"openai","model":"m1"}""");
        Write(Path.Combine("providers_llm", "openai", "models.json"), """{"models":[{"id":"m1"}]}""");
        Write(Path.Combine("providers_search", "tavily", "config.json"), """{"enabled":true,"apiKeyEnvVar":"TAVILY_KEY"}""");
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
            System.Diagnostics.Debug.WriteLine($"[ConfigSubFileMigrationTests] 清理临时目录失败: {ex.Message}");
        }
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task LoadUserSettings_MigratesAllSubFilesToYaml_AndKeepsLegacyJson() {
        var settings = await SettingsLoader.LoadUserSettingsFromDirAsync(_fs, _dir, CancellationToken.None);

        settings.Should().NotBeNull();
        settings.Current?.Theme.Should().Be("dark", "current/*.json 子文件应被合并");
        settings.Vendor.Should().ContainKey("openai", "providers_llm 子文件应被合并");
        settings.Vendor["openai"].Model.Should().Be("m1");
        settings.Vendor["openai"].Models.Should().ContainSingle(item => item.Id == "m1");
        settings.SearchProviders.Should().ContainKey("tavily", "providers_search 子文件应被合并");
        settings.SearchProviders["tavily"].Enabled.Should().BeTrue();

        AssertMigrated("settings.json", "settings.yml");
        AssertMigrated(Path.Combine("current", "ui.json"), Path.Combine("current", "ui.yml"));
        AssertMigrated(
            Path.Combine("providers_llm", "openai", "config.json"),
            Path.Combine("providers_llm", "openai", "config.yml"));
        AssertMigrated(
            Path.Combine("providers_llm", "openai", "models.json"),
            Path.Combine("providers_llm", "openai", "models.yml"));
        AssertMigrated(
            Path.Combine("providers_search", "tavily", "config.json"),
            Path.Combine("providers_search", "tavily", "config.yml"));
    }

    private void Write(string relativePath, string json) {
        var path = Path.Combine(_dir, relativePath);
        _fs.WriteAllText(path, json).AsTask().GetAwaiter().GetResult();
    }

    private void AssertMigrated(string legacyRelativePath, string yamlRelativePath) {
        var legacyPath = Path.Combine(_dir, legacyRelativePath);
        var yamlPath = Path.Combine(_dir, yamlRelativePath);
        _fs.FileExists(yamlPath).Should().BeTrue($"{yamlRelativePath} 应由首次读取自动迁移生成");
        _fs.FileExists(legacyPath).Should().BeFalse($"{legacyRelativePath} 迁移后移入 .legacy 归档，不再与 yml 并列");
        var legacyRoot = Path.Combine(Path.GetDirectoryName(yamlPath)!, ".legacy");
        _fs.DirectoryExists(legacyRoot).Should().BeTrue($"{legacyRelativePath} 应移入同目录 .legacy 归档");
        _fs.GetFiles(legacyRoot, Path.GetFileName(legacyPath), SearchOption.AllDirectories)
            .Should().ContainSingle($"{legacyRelativePath} 应保留在 .legacy 归档目录便于回滚");
        var text = _fs.ReadAllText(yamlPath).AsTask().GetAwaiter().GetResult();
        text.Should().NotStartWith("{", $"{yamlRelativePath} 必须是 YAML 而不是原样 JSON");
    }
}
