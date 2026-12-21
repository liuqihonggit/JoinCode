namespace Core.Tests.Configuration;

/// <summary>
/// DSG070 配置自检 —— 真机隔离目录往返：能读出"无效配置/冲突旧源"，且会先把旧源迁移收敛。
/// 与其它配置测试共享 AppDataConstants 全局状态，必须串行。
/// </summary>
[Collection("AppDataConstantsCollection")]
public sealed class SettingsSelfCheckTests : IDisposable {
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jcc-self-check-" + Guid.NewGuid().ToString("N"));
    private readonly IFileSystem _fs = new PhysicalFileSystem();
    private readonly string? _originalAppDataFolder;
    private bool _disposed;

    public SettingsSelfCheckTests() {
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
            System.Diagnostics.Debug.WriteLine($"[SettingsSelfCheckTests] 清理临时目录失败: {ex.Message}");
        }
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task RunAsync_ValidConfig_IsHealthy() {
        Write("settings.yml", "current:\n  profile: p1\n  theme: dark\n  autoCompactEnabled: true\n  effortLevel: medium\nvendor:\n  p1:\n    model: m1\n");

        var report = await SettingsSelfCheck.RunAsync(_fs);

        report.IsHealthy.Should().BeTrue();
        report.ErrorCount.Should().Be(0);
        report.Items.Should().Contain(i => i.Code == "healthy" && i.Level == SettingsCheckLevel.Ok);
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task RunAsync_InvalidYaml_ReportsParseErrorWithFile() {
        Write("settings.yml", "current:\n  theme: [unclosed\n");

        var report = await SettingsSelfCheck.RunAsync(_fs);

        report.HasErrors.Should().BeTrue();
        report.Items.Should().Contain(i => i.Code == "settings-parse-failed"
            && i.Message.Contains("settings.yml", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task RunAsync_InvalidValues_ReportsTypeOptionAndProfileErrors() {
        Write("settings.yml",
            "current:\n  profile: ghost\n  theme: bogus\n  autoCompactEnabled: notabool\nvendor:\n  p1:\n    model: m1\n");

        var report = await SettingsSelfCheck.RunAsync(_fs);

        report.HasErrors.Should().BeTrue();
        report.Items.Select(i => i.Code).Should().Contain([
            "invalid-boolean:autoCompactEnabled",
            "invalid-option:theme",
            "profile-not-found",
        ]);
        report.Items.First(i => i.Code == "invalid-option:theme").Hint.Should().Contain("/config set theme");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task RunAsync_LegacySources_AreMigratedBeforeChecking_SoResultIsHealthy() {
        Write("settings.yml", "current:\n  profile: p1\nvendor:\n  p1:\n    model: m1\n");
        Write("global.yml", "theme: dark\n");
        Write(Path.Combine("current", "inference.yml"), "effortLevel: high\n");

        var report = await SettingsSelfCheck.RunAsync(_fs);

        report.IsHealthy.Should().BeTrue("旧源应先被迁移折回 settings.yml 并归档，而不是永远报冲突");
        _fs.FileExists(Path.Combine(_dir, "global.yml")).Should().BeFalse();
        _fs.FileExists(Path.Combine(_dir, "current", "inference.yml")).Should().BeFalse();
        var text = (await _fs.ReadAllTextAsync(Path.Combine(_dir, "settings.yml"), CancellationToken.None));
        text.Should().Contain("theme: dark").And.Contain("effortLevel: high");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task RunAsync_DeprecatedKeyAndEmptyAuth_ReportWarningsNotErrors() {
        Write("settings.yml",
            "current:\n  profile: p1\n  preferredNotifChannel: terminal\nvendor:\n  p1:\n    model: m1\n");
        Write("auth.yml", "p1: \"\"\n");

        var report = await SettingsSelfCheck.RunAsync(_fs);

        report.IsHealthy.Should().BeTrue("警告不阻塞使用");
        report.WarningCount.Should().BeGreaterThanOrEqualTo(2);
        report.Items.Should().Contain(i => i.Code == "deprecated:preferredNotifChannel");
        report.Items.Should().Contain(i => i.Code == "auth-empty-values" && i.Message.Contains("1 个空凭据项"));
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task RunAsync_UnregisteredEntry_WarnsAndGeneratesReadmeMap() {
        Write("settings.yml", "current:\n  profile: p1\nvendor:\n  p1:\n    model: m1\n");
        Write(Path.Combine("mystery-dir", "note.txt"), "leftover");

        var report = await SettingsSelfCheck.RunAsync(_fs);

        report.IsHealthy.Should().BeTrue("未登记条目只是警告，不阻塞");
        report.Items.Should().Contain(i => i.Code == "unregistered-entry:mystery-dir/" && i.Level == SettingsCheckLevel.Warning);
        var readme = await _fs.ReadAllTextAsync(Path.Combine(_dir, "README.md"), CancellationToken.None);
        readme.Should().Contain(ConfigSurfaceDocumenter.Marker)
            .And.Contain("顶层条目表").And.Contain("`settings.yml`").And.Contain("`kvstore/`");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task RunAsync_UserAuthoredReadme_IsNotOverwritten() {
        Write("settings.yml", "current:\n  profile: p1\nvendor:\n  p1:\n    model: m1\n");
        Write("README.md", "# 我的笔记\n不要覆盖\n");

        await SettingsSelfCheck.RunAsync(_fs);

        var readme = await _fs.ReadAllTextAsync(Path.Combine(_dir, "README.md"), CancellationToken.None);
        readme.Should().Be("# 我的笔记\n不要覆盖\n");
    }

    private void Write(string relativePath, string text) {
        var full = Path.Combine(_dir, relativePath);
        var fullDir = Path.GetDirectoryName(full);
        Assert.NotNull(fullDir);
        _fs.CreateDirectory(fullDir);
        _fs.WriteAllText(full, text).AsTask().GetAwaiter().GetResult();
    }
}
