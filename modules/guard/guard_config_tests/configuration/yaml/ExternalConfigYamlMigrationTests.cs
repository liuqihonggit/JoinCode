namespace Core.Tests.Configuration;

/// <summary>
/// DSG070 v3：外部可编辑配置统一 YAML（gui/dsh/lsp/keyword/mcp）—— 迁移、归档、幂等、损坏不吞。
/// </summary>
[Collection("AppDataConstantsCollection")]
public sealed class ExternalConfigYamlMigrationTests : IDisposable {
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jcc-external-yaml-" + Guid.NewGuid().ToString("N"));
    private readonly IFileSystem _fs = new PhysicalFileSystem();
    private readonly string? _originalAppDataFolder;
    private bool _disposed;

    public ExternalConfigYamlMigrationTests() {
        _fs.CreateDirectory(_dir);
        _originalAppDataFolder = Environment.GetEnvironmentVariable(JccEnvVarEnumConstants.AppDataFolder);
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.AppDataFolder, _dir);
        AppDataConstants.Paths = AppDataPaths.FromEnvironment();
    }

    /// <inheritdoc />
    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        Environment.SetEnvironmentVariable(JccEnvVarEnumConstants.AppDataFolder, _originalAppDataFolder);
        AppDataConstants.Paths = AppDataPaths.FromEnvironment();
        try {
            if (_fs.DirectoryExists(_dir)) _fs.DeleteDirectory(_dir, recursive: true);
        } catch (IOException ex) {
            System.Diagnostics.Debug.WriteLine($"[ExternalConfigYamlMigrationTests] 清理临时目录失败: {ex.Message}");
        }
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ApplyAsync_ConvertsTopLevelAndMcpJsonToYaml_AndArchivesLegacy() {
        Write("gui-preferences.json", """{"theme":"dark","fontSize":14}""");
        Write(Path.Combine("mcp", "connections.json"), """{"connections":[{"name":"c1","endpoint":"http://localhost:1"}]}""");
        Write(Path.Combine("mcp", "auth.json"), """{"AuthConfigs":[{"AuthName":"a1","AuthType":"ApiKey"}]}""");

        var outcome = await new ExternalConfigYamlMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);

        outcome.Changed.Should().BeTrue();
        _fs.FileExists(Path.Combine(_dir, "gui-preferences.json")).Should().BeFalse();
        _fs.FileExists(Path.Combine(_dir, "gui-preferences.yml")).Should().BeTrue();
        var guiYaml = await _fs.ReadAllTextAsync(Path.Combine(_dir, "gui-preferences.yml"), CancellationToken.None);
        guiYaml.Should().Contain("theme: dark").And.Contain("fontSize: 14");

        _fs.FileExists(Path.Combine(_dir, "mcp", "connections.json")).Should().BeFalse();
        _fs.FileExists(Path.Combine(_dir, "mcp", "connections.yml")).Should().BeTrue();
        _fs.FileExists(Path.Combine(_dir, "mcp", "auth.json")).Should().BeFalse();
        _fs.FileExists(Path.Combine(_dir, "mcp", "auth.yml")).Should().BeTrue();
        Archived("connections.json").Should().ContainSingle("mcp 子目录旧 JSON 应按相对路径归档");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ApplyAsync_YamlAlreadyExists_OnlyArchivesLegacyJson_DoesNotOverwrite() {
        Write("lsp-servers.yml", "- serverId: new\n");
        Write("lsp-servers.json", """[{"serverId":"old"}]""");

        var outcome = await new ExternalConfigYamlMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);

        outcome.Changed.Should().BeTrue();
        (await _fs.ReadAllTextAsync(Path.Combine(_dir, "lsp-servers.yml"), CancellationToken.None))
            .Should().Contain("serverId: new");
        _fs.FileExists(Path.Combine(_dir, "lsp-servers.json")).Should().BeFalse();
        Archived("lsp-servers.json").Should().ContainSingle();
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ApplyAsync_InvalidJson_IsKeptForRepair_AndReportedAsConflict() {
        Write("keyword-sections.json", "{ not valid json");

        var outcome = await new ExternalConfigYamlMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);

        outcome.Changed.Should().BeTrue("冲突也要让迁移报告可见");
        outcome.ConflictedKeys.Should().Contain(k => k.Contains("keyword-sections.json"));
        _fs.FileExists(Path.Combine(_dir, "keyword-sections.json")).Should().BeTrue("损坏文件不能被吞掉或覆盖");
        _fs.FileExists(Path.Combine(_dir, "keyword-sections.yml")).Should().BeFalse();
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ApplyAsync_RunTwice_IsIdempotent() {
        Write("dsh-settings.json", """{"Namespaces":{"ui-settings":{"Revision":1,"Entries":{}}}}""");

        var first = await new ExternalConfigYamlMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);
        var second = await new ExternalConfigYamlMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);

        first.Changed.Should().BeTrue();
        second.Changed.Should().BeFalse();
    }

    private void Write(string relativePath, string text) {
        var full = Path.Combine(_dir, relativePath);
        var fullDir = Path.GetDirectoryName(full);
        Assert.NotNull(fullDir);
        _fs.CreateDirectory(fullDir);
        _fs.WriteAllText(full, text).AsTask().GetAwaiter().GetResult();
    }

    private string[] Archived(string fileName) {
        var legacyRoot = Path.Combine(_dir, ".legacy");
        return _fs.DirectoryExists(legacyRoot) ? _fs.GetFiles(legacyRoot, fileName, SearchOption.AllDirectories) : [];
    }
}
