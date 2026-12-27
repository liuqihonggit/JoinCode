namespace Hands.Tests.Integration;

/// <summary>
/// UpdateStartupCheck 单元测试 — 间隔门控、开关、自动更新分流（ADR 0226）
/// </summary>
public sealed class UpdateStartupCheckTests {
    private static readonly UpdateManifestEntry NewerEntry = new() {
        Version = "999.0.0",
        DownloadUrl = "http://test/jcc.exe",
        Sha256 = "abc",
        SizeBytes = 10,
        BundleUrl = "http://test/JoinCode-999.0.0-win-x64.zip",
        BundleSha256 = "abc",
        BundleSizeBytes = 10,
    };

    private static readonly UpdateManifestEntry LegacyEntry = new() {
        Version = "999.0.0",
        DownloadUrl = "http://test/jcc.exe",
        Sha256 = "abc",
        SizeBytes = 10,
    };

    [Fact]
    public void IsDue_NeverChecked_ReturnsTrue() {
        UpdateStartupCheck.IsDue(null, DateTimeOffset.UtcNow, 24).Should().BeTrue();
    }

    [Fact]
    public void IsDue_WithinInterval_ReturnsFalse() {
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        UpdateStartupCheck.IsDue(now.AddHours(-23), now, 24).Should().BeFalse();
    }

    [Fact]
    public void IsDue_AfterInterval_ReturnsTrue() {
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        UpdateStartupCheck.IsDue(now.AddHours(-24), now, 24).Should().BeTrue();
    }

    [Fact]
    public void IsDue_ZeroInterval_ReturnsTrueEvenJustChecked() {
        var now = DateTimeOffset.UtcNow;
        UpdateStartupCheck.IsDue(now, now, 0).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_FeatureFlagOff_SkipsWithoutCallingService() {
        using var scope = EnvVarScope.Set("JCC_UPDATE_CHECK", "0");
        var fs = TestFileSystem.Current;
        var upgrade = new Mock<IUpgradeService>();

        var outcome = await UpdateStartupCheck.RunAsync(fs, upgrade.Object, now: DateTimeOffset.UtcNow,
            stateFilePath: "/test/update-state-flag.json");

        outcome.Checked.Should().BeFalse();
        upgrade.Verify(u => u.GetUpdateEntryAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunAsync_WithinInterval_SkipsWithoutCallingService() {
        var fs = TestFileSystem.Current;
        var statePath = "/test/update-state-interval.json";
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        await fs.WriteAllTextAsync(statePath, """{"lastCheckedAt":"2026-12-19T11:00:00+00:00"}""");

        var upgrade = new Mock<IUpgradeService>();

        var outcome = await UpdateStartupCheck.RunAsync(fs, upgrade.Object, now: now, stateFilePath: statePath);

        outcome.Checked.Should().BeFalse();
        upgrade.Verify(u => u.GetUpdateEntryAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunAsync_CheckOnStartupFalse_SkipsWithoutCallingService() {
        var fs = TestFileSystem.Current;
        await ConfigLoader.SaveSettingsJsonAsync(new SettingsJson {
            Update = new UpdateSourceConfig { CheckOnStartup = false },
        }, fs);
        var upgrade = new Mock<IUpgradeService>();

        var outcome = await UpdateStartupCheck.RunAsync(fs, upgrade.Object, now: DateTimeOffset.UtcNow,
            stateFilePath: "/test/update-state-disabled.json");

        outcome.Checked.Should().BeFalse();
        upgrade.Verify(u => u.GetUpdateEntryAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunAsync_UpdateAvailable_AutoUpdateFalse_ReturnsNoticeAndWritesState() {
        var fs = TestFileSystem.Current;
        var statePath = "/test/update-state-notice.json";
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        var upgrade = new Mock<IUpgradeService>();
        upgrade.Setup(u => u.GetUpdateEntryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(NewerEntry);

        var outcome = await UpdateStartupCheck.RunAsync(fs, upgrade.Object, now: now, stateFilePath: statePath);

        outcome.Checked.Should().BeTrue();
        outcome.UpdateAvailable.Should().BeTrue();
        outcome.AutoUpdated.Should().BeFalse();
        outcome.LatestVersion.Should().Be("999.0.0");
        outcome.Message.Should().Contain("999.0.0").And.Contain("/upgrade");
        fs.FileExists(statePath).Should().BeTrue();
        upgrade.Verify(u => u.DownloadUpdateAsync(It.IsAny<UpdateManifestEntry>(), It.IsAny<IProgress<UpdateDownloadProgress>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunAsync_UpdateAvailable_AutoUpdateTrue_DownloadsBundleAndWritesPending() {
        var fs = TestFileSystem.Current;
        await ConfigLoader.SaveSettingsJsonAsync(new SettingsJson {
            Update = new UpdateSourceConfig { AutoUpdate = true },
        }, fs);
        var upgrade = new Mock<IUpgradeService>();
        upgrade.Setup(u => u.GetUpdateEntryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(NewerEntry);
        upgrade.Setup(u => u.DownloadBundleAsync(It.IsAny<UpdateManifestEntry>(), It.IsAny<IProgress<UpdateDownloadProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UpdateResult.Succeeded(downloadedPath: "/test/JoinCode-999.0.0-win-x64.zip", requiresRestart: false));

        var pendingPath = "/test/pending-update-auto.json";
        var outcome = await UpdateStartupCheck.RunAsync(fs, upgrade.Object, now: DateTimeOffset.UtcNow,
            stateFilePath: "/test/update-state-auto.json", pendingStateFilePath: pendingPath);

        outcome.Checked.Should().BeTrue();
        outcome.UpdateAvailable.Should().BeTrue();
        outcome.AutoUpdated.Should().BeTrue();
        outcome.Message.Should().Contain("999.0.0").And.Contain("下次启动");
        fs.FileExists(pendingPath).Should().BeTrue("自动更新下载整包后必须写入待安装标记，下次启动才能拉起更新器");
        var pending = await PendingUpdateBootstrap.LoadAsync(fs, pendingPath);
        pending.Should().NotBeNull();
        pending!.ZipPath.Should().Be("/test/JoinCode-999.0.0-win-x64.zip");
        upgrade.Verify(u => u.DownloadBundleAsync(It.IsAny<UpdateManifestEntry>(), It.IsAny<IProgress<UpdateDownloadProgress>?>(), It.IsAny<CancellationToken>()), Times.Once);
        upgrade.Verify(u => u.DownloadUpdateAsync(It.IsAny<UpdateManifestEntry>(), It.IsAny<IProgress<UpdateDownloadProgress>?>(), It.IsAny<CancellationToken>()), Times.Never);
        upgrade.Verify(u => u.ApplyUpdateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "整包更新不允许主进程自己替换文件（jcc-gui.exe 会被 jcc.exe 覆盖）");
    }

    [Fact]
    public async Task RunAsync_UpdateAvailable_AutoUpdateTrue_LegacyManifestWithoutBundle_NoticesOnly() {
        var fs = TestFileSystem.Current;
        await ConfigLoader.SaveSettingsJsonAsync(new SettingsJson {
            Update = new UpdateSourceConfig { AutoUpdate = true },
        }, fs);
        var upgrade = new Mock<IUpgradeService>();
        upgrade.Setup(u => u.GetUpdateEntryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(LegacyEntry);

        var outcome = await UpdateStartupCheck.RunAsync(fs, upgrade.Object, now: DateTimeOffset.UtcNow,
            stateFilePath: "/test/update-state-auto-legacy.json", pendingStateFilePath: "/test/pending-update-legacy.json");

        outcome.Checked.Should().BeTrue();
        outcome.UpdateAvailable.Should().BeTrue();
        outcome.AutoUpdated.Should().BeFalse();
        outcome.Message.Should().Contain("999.0.0").And.Contain("/upgrade");
        upgrade.Verify(u => u.DownloadBundleAsync(It.IsAny<UpdateManifestEntry>(), It.IsAny<IProgress<UpdateDownloadProgress>?>(), It.IsAny<CancellationToken>()), Times.Never,
            "旧清单没有 bundleUrl 时不能退回单文件替换，只能提示");
        upgrade.Verify(u => u.ApplyUpdateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunAsync_NoUpdate_WritesStateAndReturnsSilent() {
        var fs = TestFileSystem.Current;
        var statePath = "/test/update-state-none.json";
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        var upgrade = new Mock<IUpgradeService>();
        upgrade.Setup(u => u.GetUpdateEntryAsync(It.IsAny<CancellationToken>())).ReturnsAsync((UpdateManifestEntry?)null);

        var outcome = await UpdateStartupCheck.RunAsync(fs, upgrade.Object, now: now, stateFilePath: statePath);

        outcome.Checked.Should().BeTrue();
        outcome.UpdateAvailable.Should().BeFalse();
        outcome.Message.Should().BeNull();
        fs.FileExists(statePath).Should().BeTrue();
    }
}
