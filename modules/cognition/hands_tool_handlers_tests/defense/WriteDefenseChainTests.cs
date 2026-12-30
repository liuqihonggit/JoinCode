namespace Core.Tests;

/// <summary>
/// DSG062 P1-1 / TASK317：写入防御规则 YAML 严格加载 + 操作→步骤集合 + 命名步骤轨迹测试。
/// </summary>
public class WriteDefenseChainTests {
    private static WriteDefenseService CreateService() {
        var fs = new PhysicalFileSystem();
        var cache = new FileStateCache();
        return new WriteDefenseService(
            new SecretGuardNode(),
            new FileBackupNode(fs),
            new WriteNotifyNode(fs),
            new SandboxGuardNode(),
            new FileStateGuardNode(fs, cache),
            new FormatValidatorNode(fs),
            fs: fs);
    }

    [Fact]
    public void Rules_Default_LoadsAllOperations() {
        var rules = WriteDefenseRules.Default;
        Assert.Equal(WriteDefenseRules.AllOperations.Count, rules.Operations.Count);
        foreach (var operation in WriteDefenseRules.AllOperations) {
            var key = WriteDefenseRules.KeyOf(operation);
            Assert.True(rules.Operations.TryGetValue(key, out var steps), $"缺少操作 {key}");
            Assert.NotNull(steps);
            Assert.NotEmpty(steps);
        }
    }

    [Theory]
    [InlineData("version: 2\noperations:\n  file-write:\n    steps: [a]\n", "version")]
    [InlineData("version: 1\noperations: {}\n", "不能为空")]
    [InlineData("version: 1\noperations:\n  file-write:\n    steps: [a]\n", "缺少必需操作")]
    [InlineData("version: 1\noperations:\n  unknown-op:\n    steps: [a]\n", "未知操作")]
    [InlineData("version: 1\nextra: 1\noperations:\n  file-write:\n    steps: [a]\n", "未知字段")]
    public void Rules_Parse_InvalidYaml_ThrowsFailClosed(string yaml, string expectedFragment) {
        var ex = Assert.Throws<InvalidOperationException>(() => WriteDefenseRules.Parse(yaml, "test.yml"));
        Assert.Contains(expectedFragment, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_DefaultChainOrder_MatchesOperationStepSets() {
        var service = CreateService();

        Assert.Equal(
            ["reject-unc-path", "reject-platform-path", "resolve-sandbox", "swarm-boundary-guard", "check-team-mem-secrets", "guard-meta-memory", "require-read-before-write", "guard-stale-write", "backup-before-write"],
            service.GetChainStepIds(WriteDefenseOperation.FileWrite));
        Assert.Equal(
            [
                "reject-unc-path", "reject-platform-path", "reject-notebook-edit", "reject-identical-strings", "resolve-sandbox",
                "swarm-boundary-guard", "check-team-mem-secrets", "guard-meta-memory", "validate-settings-edit", "validate-keyword-sections-edit",
                "validate-doctor-agent-edit", "require-read-before-write", "guard-stale-write", "backup-before-write"
            ],
            service.GetChainStepIds(WriteDefenseOperation.FileEdit));
        Assert.Equal(
            ["reject-unc-path", "reject-platform-path", "reject-notebook-edit", "resolve-sandbox", "swarm-boundary-guard", "guard-meta-memory", "require-read-before-write", "guard-stale-write", "backup-before-write"],
            service.GetChainStepIds(WriteDefenseOperation.FileDeleteLines));
        Assert.Equal(
            ["reject-unc-path", "reject-platform-path", "reject-notebook-edit", "resolve-sandbox", "swarm-boundary-guard", "check-team-mem-secrets", "guard-meta-memory", "require-read-before-write", "guard-stale-write", "backup-before-write"],
            service.GetChainStepIds(WriteDefenseOperation.FileBatchEdit));
        Assert.Equal(
            ["reject-unc-path", "reject-platform-path", "resolve-sandbox", "swarm-boundary-guard", "guard-meta-memory"],
            service.GetChainStepIds(WriteDefenseOperation.FileDelete));
        Assert.Equal(
            ["reject-platform-path", "backup-before-write"],
            service.GetChainStepIds(WriteDefenseOperation.FileDeleteBackup));
        Assert.Equal(
            ["reject-platform-path", "check-team-mem-secrets", "backup-before-write"],
            service.GetChainStepIds(WriteDefenseOperation.SkillFileReplace));
        Assert.Equal(
            ["reject-platform-path", "backup-before-write"],
            service.GetChainStepIds(WriteDefenseOperation.SkillFileDelete));
    }

    [Fact]
    public async Task Service_RejectPlatformPath_ShouldBlockDevicePath_AndAllowNormalFile() {
        var service = CreateService();
        var devicePath = OperatingSystem.IsWindows() ? @"\\.\JccProbeDevice" : "/dev/sda";
        var deviceCtx = new WriteDefenseContext {
            OriginalPath = devicePath,
            ResolvedPath = devicePath,
            Operation = FileOperationType.Write,
            OperationLabel = "writing",
        };

        var rejection = await service.RejectPlatformPath(deviceCtx, CancellationToken.None);

        Assert.NotNull(rejection);
        var normalPath = Path.Combine(Path.GetTempPath(), "jcc-platform-guard-ok.txt");
        var normalCtx = new WriteDefenseContext {
            OriginalPath = normalPath,
            ResolvedPath = normalPath,
            Operation = FileOperationType.Write,
            OperationLabel = "writing",
        };
        Assert.Null(await service.RejectPlatformPath(normalCtx, CancellationToken.None));
    }

    [Fact]
    public void Service_StepOf_UnknownId_Throws() {
        var service = CreateService();
        var ex = Assert.Throws<InvalidOperationException>(() => service.StepOf(NodeId.From("not-a-real-step")));
        Assert.Contains("not-a-real-step", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteAsync_NamedSteps_RecordsTrailAndRejectedStep() {
        var diagnostic = ToolDiagnostic.Create("Blocked", "blocked by test", [new DiagnosticDetail("k", "v")], []);
        var rejection = ToolResultBuilder.Error().WithText("blocked").WithDiagnostic(diagnostic).Build();
        var executed = new List<string>();
        var defense = WriteDefense
            .Begin("/test.txt", "content", FileOperationType.Write, "writing")
            .Then(StepId.From("first"), (_, _) => { executed.Add("first"); return ValueTask.FromResult<ToolResult?>(null); })
            .Then(StepId.From("second"), (_, _) => { executed.Add("second"); return ValueTask.FromResult<ToolResult?>(rejection); })
            .Then(StepId.From("third"), (_, _) => { executed.Add("third"); return ValueTask.FromResult<ToolResult?>(null); });

        var outcome = await defense.ExecuteAsync(CancellationToken.None);

        Assert.NotNull(outcome.Rejection);
        Assert.Equal("second", outcome.RejectedStepId?.Value);
        Assert.Equal(["first", "second"], outcome.StepTrail);
        Assert.Equal(["first", "second"], executed);
        var rejectedResult = outcome.Rejection ?? throw new InvalidOperationException("expected rejection");
        var rejectedDiagnostic = rejectedResult.Diagnostic ?? throw new InvalidOperationException("expected diagnostic");
        var details = rejectedDiagnostic.Details;
        Assert.Contains(details, d => d.Key == "writeDefenseStep" && d.Value == "second");
        Assert.Contains(details, d => d.Key == "writeDefenseTrail" && d.Value == "first > second");
    }

    [Fact]
    public async Task ExecuteAsync_AllNamedStepsPass_RecordsFullTrail() {
        var defense = WriteDefense
            .Begin("/test.txt", "content", FileOperationType.Write, "writing")
            .Then(StepId.From("alpha"), (_, _) => ValueTask.FromResult<ToolResult?>(null))
            .Then(StepId.From("beta"), (_, _) => ValueTask.FromResult<ToolResult?>(null));

        var outcome = await defense.ExecuteAsync(CancellationToken.None);

        Assert.Null(outcome.Rejection);
        Assert.Null(outcome.RejectedStepId);
        Assert.Equal(["alpha", "beta"], outcome.StepTrail);
    }

    [Fact]
    public async Task ExecuteAsync_RejectionWithoutDiagnostic_StillAttachesTrace() {
        var rejection = ToolResultBuilder.Error().WithText("plain rejection").Build();
        var defense = WriteDefense
            .Begin("/test.txt", "content", FileOperationType.Write, "writing")
            .Then(StepId.From("only-step"), (_, _) => ValueTask.FromResult<ToolResult?>(rejection));

        var outcome = await defense.ExecuteAsync(CancellationToken.None);

        Assert.NotNull(outcome.Rejection?.Diagnostic);
        var diagnostic = outcome.Rejection?.Diagnostic ?? throw new InvalidOperationException("expected diagnostic");
        var details = diagnostic.Details;
        Assert.Contains(details, d => d.Key == "writeDefenseStep" && d.Value == "only-step");
        Assert.Contains(details, d => d.Key == "writeDefenseTrail" && d.Value == "only-step");
    }
}