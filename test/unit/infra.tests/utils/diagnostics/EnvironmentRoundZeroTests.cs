namespace Infra.Utils.Tests;

/// <summary>第 0 轮环境预检（DSG074）— 工具版本、指令文件与首轮引导卡。</summary>
public sealed class EnvironmentRoundZeroTests {
    private sealed class StubProcessService : IProcessService {
        private readonly Dictionary<string, Func<ProcessOptions, ProcessResult>> _handlers = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, int> Calls => _calls;

        public StubProcessService On(string fileName, int exitCode, string stdout = "", string stderr = "") {
            _handlers[fileName] = _ => Result(exitCode, stdout, stderr);
            return this;
        }

        public StubProcessService OnThrow(string fileName) {
            _handlers[fileName] = _ => throw new InvalidOperationException("not found");
            return this;
        }

        public Task<ProcessResult> ExecuteAsync(ProcessOptions options, CancellationToken ct = default) {
            _calls.AddOrUpdate(options.FileName, 1, static (_, count) => count + 1);
            if (!_handlers.TryGetValue(options.FileName, out var handler)) throw new InvalidOperationException($"command not found: {options.FileName}");
            return Task.FromResult(handler(options));
        }

        public Task<IInteractiveProcess> StartInteractiveAsync(InteractiveProcessOptions options, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> OpenAsync(string path, CancellationToken ct = default) => Task.FromResult(false);
        public Task<string?> FindExecutableAsync(string name, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public bool IsProcessRunning(string processName) => false;

        private static ProcessResult Result(int exitCode, string stdout, string stderr) =>
            new() { ExitCode = exitCode, StandardOutput = stdout, StandardError = stderr, ExecutionTime = TimeSpan.Zero };
    }

    [Fact]
    public async Task Probe_DetectsPythonPowerShellNodeVersionsAndInstructionFiles() {
        var fs = new InMemoryFileSystem();
        var cwd = Path.Combine(Path.GetTempPath(), "round0-probe-repo");
        fs.CreateDirectory(cwd);
        await fs.WriteAllText(Path.Combine(cwd, "AGENTS.md"), "# rules");
        await fs.WriteAllText(Path.Combine(cwd, "package.json"), "{}");
        await fs.WriteAllText(Path.Combine(cwd, "deploy.ps1"), "echo hi");
        var process = new StubProcessService()
            .On("python", 0, "Python 3.12.4")
            .On("pwsh", 1)
            .On("powershell", 0, "5.1.22621.1")
            .On("node", 0, "v22.11.0");
        var probe = new EnvironmentRoundZeroProbe(fs, process);
        var config = new Infrastructure.Diagnostics.RuntimeRoundZeroConfig {
            Tools = ["python", "powershell", "node"],
            InstructionFiles = ["AGENTS.md", "CLAUDE.md"],
            ToolTimeoutMs = 1500,
            UniversalRecommendTools = ["python"],
            ProjectMarkers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) {
                ["node"] = ["package.json"],
                ["powershell"] = ["*.ps1"],
            },
        };

        var facts = await probe.ProbeAsync(cwd, config);

        facts.Should().ContainSingle(f => f.Name == "python" && f.Present && f.Version == "3.12.4" && f.Detail == "python"
            && f.RecommendedForProject && f.RecommendationReason == "通用");
        facts.Should().ContainSingle(f => f.Name == "powershell" && f.Present && f.Version == "5.1.22621.1" && f.Detail == "powershell"
            && f.RecommendedForProject && f.RecommendationReason == "*.ps1");
        facts.Should().ContainSingle(f => f.Name == "node" && f.Present && f.Version == "22.11.0" && f.InstallCommand == null
            && f.RecommendedForProject && f.RecommendationReason == "package.json");
        facts.Should().ContainSingle(f => f.Name == "AGENTS.md" && f.Kind == Infrastructure.Diagnostics.EnvironmentFactKind.InstructionFile
            && f.Present && f.Detail == Path.Combine(cwd, "AGENTS.md"));
        facts.Should().ContainSingle(f => f.Name == "CLAUDE.md" && !f.Present);
        Infrastructure.Diagnostics.EnvironmentRoundZeroFormatter.Format(facts)
            .Should().BeEmpty("已安装工具与已加载规则已在首次系统提示词中，没有可执行建议时零注入");
    }

    [Fact]
    public async Task Probe_MissingTool_CarriesInstallHint_AndFormatterShowsOnlyActionable() {
        var fs = new InMemoryFileSystem();
        var cwd = Path.Combine(Path.GetTempPath(), "round0-missing-repo");
        fs.CreateDirectory(cwd);
        await fs.WriteAllText(Path.Combine(cwd, "package.json"), "{}");
        var process = new StubProcessService().OnThrow("node").OnThrow("python").OnThrow("python3");
        var probe = new EnvironmentRoundZeroProbe(fs, process);
        var config = new Infrastructure.Diagnostics.RuntimeRoundZeroConfig {
            Tools = ["node", "python"], ToolTimeoutMs = 1000,
            UniversalRecommendTools = ["python"],
            ProjectMarkers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["node"] = ["package.json"] },
        };

        var facts = await probe.ProbeAsync(cwd, config);

        var node = facts.Should().ContainSingle(f => f.Name == "node" && !f.Present).Subject;
        node.InstallCommand.Should().NotBeNullOrWhiteSpace("未安装工具应附带平台推荐安装命令");
        node.RecommendedForProject.Should().BeTrue();
        node.RecommendationReason.Should().Be("package.json");
        var python = facts.Should().ContainSingle(f => f.Name == "python" && !f.Present).Subject;
        python.RecommendedForProject.Should().BeTrue("python 是通用推荐工具");
        var card = Infrastructure.Diagnostics.EnvironmentRoundZeroFormatter.Format(facts);
        card.Should().StartWith("<environment_round_zero");
        card.Should().Contain("node(package.json)=未安装[安装: " + node.InstallCommand);
        card.Should().Contain("python(通用)=未安装");
        card.Should().Contain("勿直接调用缺失工具");
        Infrastructure.Diagnostics.EnvironmentInstallCatalog.TryGetPlan("node", out var plan).Should().BeTrue();
        Assert.NotNull(plan);
        plan.DisplayCommand.Should().Be(node.InstallCommand);
    }

    [Fact]
    public async Task Probe_Formatter_ShowsBackgroundInstallTaskId_AndSkipsNonProjectMissingTools() {
        var fs = new InMemoryFileSystem();
        var cwd = Path.Combine(Path.GetTempPath(), "round0-bg-repo");
        fs.CreateDirectory(cwd);
        await fs.WriteAllText(Path.Combine(cwd, "package.json"), "{}");
        var process = new StubProcessService().OnThrow("node").OnThrow("powershell").OnThrow("pwsh");
        var probe = new EnvironmentRoundZeroProbe(fs, process);
        var config = new Infrastructure.Diagnostics.RuntimeRoundZeroConfig {
            Tools = ["node", "powershell"], ToolTimeoutMs = 1000,
            ProjectMarkers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["node"] = ["package.json"] },
        };
        var facts = await probe.ProbeAsync(cwd, config);

        facts.Should().ContainSingle(f => f.Name == "powershell" && !f.Present && !f.RecommendedForProject,
            "项目未命中 PowerShell 标记时不盲目推荐");
        var background = facts.Select(f => f with { InstallTaskId = TaskId.From("tooltask-abc") }).ToList();
        var card = Infrastructure.Diagnostics.EnvironmentRoundZeroFormatter.Format(background);
        card.Should().Contain("node(package.json)=未安装(后台安装中 tooltask-abc)");
        card.Should().NotContain("powershell");
    }

    [Fact]
    public async Task ProbeToolsSync_ReusesCachedToolResult_AndFormatsDisplayLines() {
        var fs = new InMemoryFileSystem();
        var process = new StubProcessService().On("python", 0, "Python 3.12.4").On("pwsh", 0, "7.4.6").OnThrow("node");
        var probe = new EnvironmentRoundZeroProbe(fs, process);

        var syncFacts = probe.ProbeToolsSync(["python", "powershell"], 1000);

        syncFacts.Should().ContainSingle(f => f.Name == "python" && f.Present);
        Infrastructure.Diagnostics.EnvironmentRoundZeroProbe.FormatDisplayLine(
            syncFacts.First(f => f.Name == "python")).Should().Be("Python 3.12.4");
        Infrastructure.Diagnostics.EnvironmentRoundZeroProbe.FormatDisplayLine(
            syncFacts.First(f => f.Name == "powershell")).Should().Be("PowerShell 7+ 7.4.6");
        process.Calls["python"].Should().Be(1);
        // 异步探测命中同一工具缓存，不再重复起进程
        var asyncFacts = await probe.ProbeAsync("/repo", new Infrastructure.Diagnostics.RuntimeRoundZeroConfig { Tools = ["python"], ToolTimeoutMs = 1000 });
        asyncFacts.Should().ContainSingle(f => f.Name == "python" && f.Version == "3.12.4");
        process.Calls["python"].Should().Be(1);
    }

    [Fact]
    public async Task Probe_FallsBackToPython3_AndCachesToolDetection() {
        var fs = new InMemoryFileSystem();
        var process = new StubProcessService()
            .On("python", 1)
            .On("python3", 0, "Python 3.11.8")
            .OnThrow("node");
        var probe = new EnvironmentRoundZeroProbe(fs, process);
        var config = new Infrastructure.Diagnostics.RuntimeRoundZeroConfig {
            Tools = ["python", "node"], ToolTimeoutMs = 1000,
        };

        var first = await probe.ProbeAsync("/repo", config);
        var second = await probe.ProbeAsync("/repo", config);

        first.Should().ContainSingle(f => f.Name == "python" && f.Present && f.Version == "3.11.8" && f.Detail == "python3");
        first.Should().ContainSingle(f => f.Name == "node" && !f.Present);
        second.Should().ContainSingle(f => f.Name == "python" && f.Version == "3.11.8");
        process.Calls["python"].Should().Be(1, "工具版本探测命中进程内缓存");
        process.Calls["python3"].Should().Be(1);
    }

    [Fact]
    public void RoundZeroMachine_HappyAndDegradedLifecycles() {
        var machine = new Infrastructure.Diagnostics.EnvironmentRoundZeroMachine();
        machine.State.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Pending);
        machine.Begin();
        machine.State.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Probing);
        machine.CompleteCapture(new Infrastructure.Diagnostics.EnvironmentRoundZeroResult(), degraded: false);
        machine.State.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Recommending);
        machine.SetRecommendations(1);
        machine.State.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Ready);
        machine.MarkDelivered();
        machine.State.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Delivered);

        var degraded = new Infrastructure.Diagnostics.EnvironmentRoundZeroMachine();
        degraded.Begin();
        degraded.CompleteCapture(new Infrastructure.Diagnostics.EnvironmentRoundZeroResult(), degraded: true);
        degraded.State.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Degraded);
        degraded.MarkDelivered();
        degraded.State.Should().Be(Infrastructure.Diagnostics.EnvironmentRoundZeroState.Delivered);
    }
}
