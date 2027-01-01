namespace Core.Tests.Query.Perception;

/// <summary>感知独立进程契约与目录接线属性测试（ADR 0244 D3）。</summary>
public sealed class PerceptionDaemonContractTests {
    [Fact]
    public void PortDerivation_IsDeterministic_AndNormalizesPathVariants() {
        const int basePort = 43000;
        var directories = new[] {
            Path.Combine("D:", "project", "w1", ".xxx", "e2e", "daemon"),
            Path.Combine("C:", "Users", "tester", "AppData", "Local", "Jcc", "appdata"),
            "/home/tester/.local/share/jcc",
        };
        foreach (var directory in directories) {
            var expectedHash = PerceptionDaemonRoutes.ComputeAppDataHash(directory);
            var expectedPort = PerceptionDaemonRoutes.ComputePort(basePort, directory);
            expectedHash.Should().MatchRegex("^[0-9a-f]{8}$");
            expectedPort.Should().BeInRange(basePort, basePort + 3999);

            var variants = new[] {
                directory,
                directory + "/",
                directory.Replace('/', '\\'),
                directory.Replace('/', '\\') + "\\",
                directory.ToLowerInvariant(),
                directory.ToUpperInvariant() + " ",
            };
            foreach (var variant in variants) {
                PerceptionDaemonRoutes.ComputeAppDataHash(variant).Should().Be(expectedHash, "路径等价写法必须推导出同一 appdata 哈希（变体 {0}）", variant);
                PerceptionDaemonRoutes.ComputePort(basePort, variant).Should().Be(expectedPort, "路径等价写法必须推导出同一端口（变体 {0}）", variant);
            }
        }

        // 属性：200 个生成目录的端口始终落在 [basePort, basePort+4000) 且重复计算一致。
        for (var i = 0; i < 200; i++) {
            var path = $"/tmp/jcc/appdata/{i}/instance-{(i * 7919) % 997}";
            var first = PerceptionDaemonRoutes.ComputePort(basePort, path);
            var second = PerceptionDaemonRoutes.ComputePort(basePort, path);
            first.Should().Be(second);
            first.Should().BeInRange(basePort, basePort + 3999);
        }
        directories.Select(directory => PerceptionDaemonRoutes.ComputeAppDataHash(directory)).Distinct().Should().HaveCount(directories.Length);
    }

    [Fact]
    public void PortDerivation_TreatsTrailingBackslashAsDirectorySeparator_OnAnyPlatform() {
        var canonical = "/home/tester/.local/share/jcc";
        var withBackslash = "\\home\\tester\\.local\\share\\jcc\\";
        PerceptionDaemonRoutes.ComputeAppDataHash(withBackslash).Should().Be(PerceptionDaemonRoutes.ComputeAppDataHash(canonical));
        PerceptionDaemonRoutes.ComputePort(43000, withBackslash).Should().Be(PerceptionDaemonRoutes.ComputePort(43000, canonical));
    }

    [Fact]
    public void DaemonStartInfo_DetachesStandardIo_OnUnix_AndUsesShellExecOnWindows() {
        var args = new[] { "--port", "43000", "--app-data-hash", "abcd1234" };
        var unix = PerceptionDaemonLauncher.CreateDaemonStartInfo("/opt/jcc/jccperception", args, isWindows: false);
        unix.FileName.Should().Be("/bin/sh");
        unix.UseShellExecute.Should().BeFalse();
        unix.ArgumentList.Should().HaveCount(args.Length + 3);
        unix.ArgumentList[0].Should().Be("-c");
        unix.ArgumentList[1].Should().Contain("nohup").And.Contain("</dev/null").And.Contain(">/dev/null 2>&1 &");
        unix.ArgumentList[2].Should().Be("/opt/jcc/jccperception");
        unix.ArgumentList.Skip(3).Should().Equal(args);

        var windowsExe = Path.Combine(Path.GetTempPath(), "jccperception.exe");
        var windows = PerceptionDaemonLauncher.CreateDaemonStartInfo(windowsExe, args, isWindows: true);
        windows.FileName.Should().Be(windowsExe);
        windows.UseShellExecute.Should().BeTrue();
        windows.Arguments.Should().Be("--port 43000 --app-data-hash abcd1234");
    }

    [Fact]
    public void WatchKinds_ExposeOnlyReadOnlyProbes_AndFileContainsAndHeartbeatStaleRequireValue() {
        PerceptionDaemonWatchKinds.All.Should().OnlyHaveUniqueItems().And.HaveCount(7);
        PerceptionDaemonWatchKinds.All.Should().BeEquivalentTo(new[] {
            PerceptionDaemonWatchKinds.FileExists,
            PerceptionDaemonWatchKinds.FileChanged,
            PerceptionDaemonWatchKinds.FileContains,
            PerceptionDaemonWatchKinds.ProcessAlive,
            PerceptionDaemonWatchKinds.GitHead,
            PerceptionDaemonWatchKinds.GitDirty,
            PerceptionDaemonWatchKinds.HeartbeatStale,
        });
        foreach (var kind in PerceptionDaemonWatchKinds.All) {
            PerceptionDaemonWatchKinds.IsKnown(kind).Should().BeTrue();
            PerceptionDaemonWatchKinds.RequiresValue(kind).Should().Be(
                kind == PerceptionDaemonWatchKinds.FileContains || kind == PerceptionDaemonWatchKinds.HeartbeatStale,
                "file_contains 需要匹配文本，heartbeat_stale 需要停滞阈值毫秒（{0}）", kind);
        }
        PerceptionDaemonWatchKinds.IsKnown("shell").Should().BeFalse();
        PerceptionDaemonWatchKinds.IsKnown("").Should().BeFalse();
        PerceptionDaemonWatchKinds.IsKnown(null).Should().BeFalse();
    }

    [Fact]
    public void Catalog_ContainsDaemonProviderAndRule_WiredToPerceptionDaemonFlag() {
        var catalog = PerceptionCatalog.Default;
        var provider = catalog.Providers.Should().ContainSingle(item => item.Id == PerceptionProviderIds.Daemon).Subject;
        provider.FeatureFlag.Should().Be("PerceptionDaemon");
        provider.Enabled.Should().BeTrue();
        provider.Order.Should().BeGreaterThan(0);

        var rule = catalog.Rules.Should().ContainSingle(item => item.Id == PerceptionRuleIds.DaemonWatchesActive).Subject;
        rule.Version.Should().Be("1");
        rule.Options.Should().BeEmpty("daemon watch 规则只记录评估，不生成推荐选项");
    }

    [Fact]
    public async Task DaemonSource_WithoutAvailableEndpoint_IsExplicitlyUnavailable() {
        var source = new DaemonPerceptionSource(null, available: false, sessionId: SessionId.From("s1"));
        source.Name.Should().Be(PerceptionProviderIds.Daemon);
        var result = await source.CollectAsync(CancellationToken.None);
        result.Unavailable.Should().BeTrue("daemon 不可达必须显式降级而不是假装无任务");
        result.Handles.Should().BeEmpty();
        result.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task WatchdogTelemetryReporter_CleanExitMarker_DistinguishesExitFromHang() {
        // 回归：正常退出曾被误报为卡死（fix 2027-01-02）— exiting 终态必须跳过远端上报
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        var reporter = new WatchdogTelemetryReporter(EndpointUrl.Empty, fs); // 端点 Empty — 只测终态判定
        var exitingPath = Path.Combine(Path.GetTempPath(), "jcc-wd-exit.json");
        var runningPath = Path.Combine(Path.GetTempPath(), "jcc-wd-run.json");
        var missingPath = Path.Combine(Path.GetTempPath(), "jcc-wd-missing.json");
        await fs.WriteAllTextAsync(exitingPath, "{\"pid\":1,\"state\":\"exiting\",\"updatedAt\":\"2027-01-02T00:00:00Z\"}");
        await fs.WriteAllTextAsync(runningPath, "{\"pid\":2,\"state\":\"running\",\"updatedAt\":\"2027-01-02T00:00:00Z\"}");
        reporter.IsCleanExit(exitingPath).Should().BeTrue("exiting 终态 = 正常退出（DELETE 丢失兜底），上报必须跳过");
        reporter.IsCleanExit(runningPath).Should().BeFalse("running 终态 = 可能卡死，仍需上报");
        reporter.IsCleanExit(missingPath).Should().BeFalse("心跳文件缺失 = 异常退出，仍需上报");
    }

    [Fact]
    public async Task HeartbeatStaleProbe_TriggersOnlyOnStalenessOrMissing() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        var probe = new PerceptionWatchProbe(fs);
        const int maxContentBytes = 4096;

        var freshPath = Path.Combine(Path.GetTempPath(), "jcc-wd-probe-fresh.json");
        await fs.WriteAllTextAsync(freshPath, "{\"pid\":1,\"state\":\"running\"}");
        var fresh = probe.Evaluate(PerceptionDaemonWatchKinds.HeartbeatStale, freshPath, "60000", "", maxContentBytes);
        fresh.Met.Should().BeFalse("新鲜心跳不得触发");
        fresh.Reason.Should().Be("fresh");

        var stalePath = Path.Combine(Path.GetTempPath(), "jcc-wd-probe-stale.json");
        await fs.WriteAllTextAsync(stalePath, "{\"pid\":2,\"state\":\"running\"}");
        fs.SetLastWriteTimeUtc(stalePath, DateTime.UtcNow.AddMinutes(-2));
        var stale = probe.Evaluate(PerceptionDaemonWatchKinds.HeartbeatStale, stalePath, "60000", "", maxContentBytes);
        stale.Met.Should().BeTrue("停滞超阈值必须触发（卡死/异常退出）");
        stale.Reason.Should().StartWith("stale:").And.Contain("threshold:60000ms");

        var missingPath = Path.Combine(Path.GetTempPath(), "jcc-wd-probe-missing.json");
        var missing = probe.Evaluate(PerceptionDaemonWatchKinds.HeartbeatStale, missingPath, "1000", "", maxContentBytes);
        missing.Met.Should().BeTrue("心跳文件缺失 = 异常退出，必须触发");
        missing.Reason.Should().Be("heartbeat-missing");

        var invalid = probe.Evaluate(PerceptionDaemonWatchKinds.HeartbeatStale, freshPath, "not-a-number", "", maxContentBytes);
        invalid.Met.Should().BeFalse("非法阈值不触发");
        invalid.Reason.Should().Be("invalid-threshold");
    }
}