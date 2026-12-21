namespace Core.Tests.Configuration;

/// <summary>
/// DSG070 v2 单文件配置收敛迁移 —— 真实文件系统往返：
/// current/*.yml 与 global.yml 折回 settings.yml，旧源移入 .legacy，重复执行无副作用。
/// 与其它配置测试共享 AppDataConstants 全局状态，必须串行。
/// </summary>
[Collection("AppDataConstantsCollection")]
public sealed class SingleSettingsFileMigrationTests : IDisposable {
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jcc-single-migration-" + Guid.NewGuid().ToString("N"));
    private readonly IFileSystem _fs = new PhysicalFileSystem();
    private readonly string? _originalAppDataFolder;
    private bool _disposed;

    public SingleSettingsFileMigrationTests() {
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
            System.Diagnostics.Debug.WriteLine($"[SingleSettingsFileMigrationTests] 清理临时目录失败: {ex.Message}");
        }
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ApplyAsync_FoldsCurrentAndGlobalIntoMainSettings_AndArchivesSources() {
        // Given: 主文件 current.theme=light / effortLevel=low；子文件 effortLevel=medium；
        // global theme=dark + editorMode=vim；旧 statusline 字段名
        Write("settings.yml",
            "current:\n  profile: p1\n  theme: light\n  effortLevel: low\n  statusline:\n    enabled: true\n    format: '{model}'\nautoFetchModels: true\n");
        Write(Path.Combine("current", "inference.yml"), "effortLevel: medium\nfastMode: true\n");
        Write(Path.Combine("current", "ui.yml"), "{}");
        Write("global.yml", "theme: dark\neditorMode: vim\nautoCompactEnabled: false\n");

        // When
        var outcome = await new SingleSettingsFileMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);

        // Then: 值按迁移前运行时权威源收敛
        outcome.Changed.Should().BeTrue();
        var root = await ReadSettingsAsync();
        var current = Require(root["current"]).AsObject();
        Require(current["theme"]).GetValue<string>().Should().Be("dark", "theme 迁移前运行时读 global.yml，以 global 为准");
        Require(current["editorMode"]).GetValue<string>().Should().Be("vim", "editorMode 以 global 为准");
        Require(current["effortLevel"]).GetValue<string>().Should().Be("medium", "current/*.yml 覆盖主文件");
        Require(current["fastMode"]).GetValue<bool>().Should().BeTrue();
        Require(current["autoCompactEnabled"]).GetValue<bool>().Should().BeFalse("global 独有的键也折回主文件");
        var statusLine = Require(current["statusLine"]).AsObject();
        Require(statusLine["enabled"]).GetValue<bool>().Should().BeTrue("statusline 字段名统一为 statusLine");
        Require(statusLine["format"]).GetValue<string>().Should().Be("{model}");
        current["statusline"].Should().BeNull("旧字段名已移除");
        Require(current["profile"]).GetValue<string>().Should().Be("p1");

        // 旧源已归档（可回滚，但不在主路径）
        _fs.FileExists(Path.Combine(_dir, "global.yml")).Should().BeFalse();
        _fs.FileExists(Path.Combine(_dir, "current", "inference.yml")).Should().BeFalse();
        ArchivedFiles("global.yml").Should().ContainSingle("global.yml 应移入 .legacy 归档");
        ArchivedFiles("inference.yml").Should().ContainSingle("current 子文件应移入 .legacy 归档");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ApplyAsync_RunTwice_IsIdempotent() {
        Write("settings.yml", "current:\n  profile: p1\n");
        Write("global.yml", "theme: dark\n");

        var first = await new SingleSettingsFileMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);
        var second = await new SingleSettingsFileMigration().ApplyAsync(_fs, logger: null, CancellationToken.None);

        first.Changed.Should().BeTrue();
        second.Changed.Should().BeFalse("第二次执行没有可折叠的源，不应再写盘");
        var persistedRoot = await ReadSettingsAsync();
        var persistedCurrent = Require(persistedRoot["current"]).AsObject();
        Require(persistedCurrent["theme"]).GetValue<string>().Should().Be("dark");
    }

    private void Write(string relativePath, string text) {
        var full = Path.Combine(_dir, relativePath);
        var fullDir = Path.GetDirectoryName(full);
        Assert.NotNull(fullDir);
        _fs.CreateDirectory(fullDir);
        _fs.WriteAllText(full, text).AsTask().GetAwaiter().GetResult();
    }

    private static System.Text.Json.Nodes.JsonNode Require(System.Text.Json.Nodes.JsonNode? node) {
        Assert.NotNull(node);
        return node;
    }

    private string[] ArchivedFiles(string fileName) {
        var legacyRoot = Path.Combine(_dir, ".legacy");
        return _fs.DirectoryExists(legacyRoot)
            ? _fs.GetFiles(legacyRoot, fileName, SearchOption.AllDirectories)
            : [];
    }

    private async Task<System.Text.Json.Nodes.JsonObject> ReadSettingsAsync() {
        var path = Path.Combine(_dir, "settings.yml");
        var text = await _fs.ReadAllTextAsync(path, CancellationToken.None);
        var json = ConfigTextFormat.ToJson(path, text);
        return (System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject)
            ?? throw new InvalidOperationException("settings.yml 解析结果不是对象");
    }
}
