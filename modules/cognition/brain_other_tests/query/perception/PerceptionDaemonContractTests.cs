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
    public void WatchKinds_ExposeOnlyReadOnlyProbes_AndOnlyFileContainsRequiresValue() {
        PerceptionDaemonWatchKinds.All.Should().OnlyHaveUniqueItems().And.HaveCount(6);
        PerceptionDaemonWatchKinds.All.Should().BeEquivalentTo(new[] {
            PerceptionDaemonWatchKinds.FileExists,
            PerceptionDaemonWatchKinds.FileChanged,
            PerceptionDaemonWatchKinds.FileContains,
            PerceptionDaemonWatchKinds.ProcessAlive,
            PerceptionDaemonWatchKinds.GitHead,
            PerceptionDaemonWatchKinds.GitDirty,
        });
        foreach (var kind in PerceptionDaemonWatchKinds.All) {
            PerceptionDaemonWatchKinds.IsKnown(kind).Should().BeTrue();
            PerceptionDaemonWatchKinds.RequiresValue(kind).Should().Be(kind == PerceptionDaemonWatchKinds.FileContains, "只有 file_contains 需要 --value（{0}）", kind);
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
}