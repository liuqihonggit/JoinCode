namespace Guard.Security.Tests;

/// <summary>
/// DSG062 P1-3 / TASK317：权限模式 × 危险等级矩阵严格加载、完整覆盖、未知模式/等级 fail-closed 与轨迹测试。
/// </summary>
public class PermissionDecisionMatrixTests {
    private static string LoadDefaultYaml() {
        using var stream = typeof(PermissionDecisionMatrix).Assembly.GetManifestResourceStream(PermissionDecisionMatrix.ResourceName)
            ?? throw new InvalidOperationException($"缺少内嵌资源 {PermissionDecisionMatrix.ResourceName}");
        using var reader = new StreamReader(stream);
        // 内嵌资源在 core.autocrlf=true 的工作区会变成 CRLF；先归一为 LF，避免按行变异受检出配置影响。
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    private static PermissionCheckContext CreateContext(PermissionMode mode, string command) {
        var args = new Dictionary<string, JsonElement> {
            ["command"] = JsonSerializer.SerializeToElement(command, HooksJsonContext.Default.String)
        };
        return new PermissionCheckContext {
            ToolName = "bash",
            Arguments = args,
            CurrentMode = mode,
            Config = PermissionConfig.CreateDefault(),
            AutoApprovedTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            AutoRejectedTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };
    }

    [Fact]
    public void Default_CoversAllModeLevelCombinations_AndDeleteRows() {
        var matrix = PermissionDecisionMatrix.Default;
        foreach (var mode in PermissionDecisionMatrix.AllModes) {
            Assert.True(matrix.IsKnownMode(mode), $"缺少模式 {mode}");
            Assert.True(matrix.TryGetDeleteDecision(mode, out _), $"delete_actions 缺少模式 {mode}");
            foreach (var level in PermissionDecisionMatrix.AllLevels) {
                Assert.True(matrix.TryGetRiskDecision(mode, level, out var decision), $"缺少组合 {mode} × {level}");
                Assert.False(decision.IsFailClosed);
                Assert.False(string.IsNullOrWhiteSpace(decision.AuditResult));
            }
        }

        Assert.Equal(PermissionDecisionAction.Deny, Get(PermissionMode.Auto, CommandDangerLevel.Execution).Action);
        Assert.Equal(PermissionDecisionAction.Ask, Get(PermissionMode.Ask, CommandDangerLevel.LightValidation).Action);
        Assert.Equal(PermissionDecisionAction.Allow, Get(PermissionMode.Plan, CommandDangerLevel.LightValidation).Action);
        Assert.Equal(PermissionDecisionAction.Deny, Get(PermissionMode.Plan, CommandDangerLevel.Execution).Action);
        Assert.Equal(PermissionDecisionAction.AuditOnly, Get(PermissionMode.Unattended, CommandDangerLevel.Execution).Action);
        Assert.Equal(PermissionDecisionAction.Allow, Get(PermissionMode.Bypass, CommandDangerLevel.LightValidation).Action);
        foreach (var mode in PermissionDecisionMatrix.AllModes) {
            Assert.Equal(PermissionDecisionAction.Deny, Get(mode, CommandDangerLevel.Dangerous).Action);
        }
        Assert.Equal(PermissionDecisionAction.Deny, matrix.DeleteActions[PermissionMode.Auto].Action);
        Assert.Equal(PermissionDecisionAction.Ask, matrix.DeleteActions[PermissionMode.Ask].Action);
        Assert.Equal(PermissionDecisionAction.Deny, matrix.DeleteActions[PermissionMode.Plan].Action);
        Assert.Equal(PermissionDecisionAction.Deny, matrix.DeleteActions[PermissionMode.Unattended].Action);
        Assert.Equal(PermissionDecisionAction.Deny, matrix.DeleteActions[PermissionMode.Bypass].Action);

        static PermissionMatrixDecision Get(PermissionMode mode, CommandDangerLevel level) {
            Assert.True(PermissionDecisionMatrix.Default.TryGetRiskDecision(mode, level, out var decision));
            return decision;
        }
    }

    [Theory]
    [InlineData("version: 2\nrisk_actions: {}\ndelete_actions: {}\n", "version")]
    [InlineData("version: 1\nrisk_actions: {}\ndelete_actions: {}\n", "risk_actions 缺少必填项 'plan'")]
    [InlineData("version: 1\nunknown_key: 1\nrisk_actions: {}\ndelete_actions: {}\n", "未知字段 'unknown_key'")]
    public void Parse_InvalidYaml_ThrowsFailClosed(string yaml, string expectedFragment) {
        var ex = Assert.Throws<InvalidOperationException>(() => PermissionDecisionMatrix.Parse(yaml, "test.yml"));
        Assert.Contains(expectedFragment, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows() {
        var valid = LoadDefaultYaml();

        var badAction = valid.Replace("action: ask", "action: explode", StringComparison.Ordinal);
        var badActionEx = Assert.Throws<InvalidOperationException>(() => PermissionDecisionMatrix.Parse(badAction, "bad-action.yml"));
        Assert.Contains("非法 action", badActionEx.Message, StringComparison.Ordinal);

        var missingLevel = valid.Replace("    light: { action: deny, audit_result: Rejected }\n", "", StringComparison.Ordinal);
        var missingLevelEx = Assert.Throws<InvalidOperationException>(() => PermissionDecisionMatrix.Parse(missingLevel, "missing-level.yml"));
        Assert.Contains("缺少必填项 'light'", missingLevelEx.Message, StringComparison.Ordinal);

        var missingDeleteMode = valid.Replace("  plan: { action: deny, audit_result: Rejected }\n", "", StringComparison.Ordinal);
        var missingDeleteEx = Assert.Throws<InvalidOperationException>(() => PermissionDecisionMatrix.Parse(missingDeleteMode, "missing-delete-mode.yml"));
        Assert.Contains("delete_actions 缺少必填项 'plan'", missingDeleteEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryGetRiskDecision_UnknownEnums_ReturnsFailClosedDeny() {
        var matrix = PermissionDecisionMatrix.Default;
        Assert.False(matrix.TryGetRiskDecision((PermissionMode)999, CommandDangerLevel.Execution, out var unknownMode));
        Assert.Equal(PermissionDecisionAction.Deny, unknownMode.Action);
        Assert.True(unknownMode.IsFailClosed);

        Assert.False(matrix.TryGetRiskDecision(PermissionMode.Auto, (CommandDangerLevel)999, out var unknownLevel));
        Assert.Equal(PermissionDecisionAction.Deny, unknownLevel.Action);
        Assert.True(unknownLevel.IsFailClosed);

        Assert.False(matrix.TryGetDeleteDecision((PermissionMode)999, out var unknownDelete));
        Assert.Equal(PermissionDecisionAction.Deny, unknownDelete.Action);
    }

    [Fact]
    public async Task Middleware_UnknownMode_FailClosedDeniesBeforeNext() {
        await using var middleware = new DangerousCommandProtectionMiddleware(dangerClassifier: new CommandDangerClassifier());
        var context = CreateContext((PermissionMode)999, "ls");
        var nextCalled = false;

        await middleware.InvokeAsync(context, (_, _) => { nextCalled = true; return Task.CompletedTask; }, CancellationToken.None);

        nextCalled.Should().BeFalse("未知模式必须 fail-closed，不得穿透到后续管道");
        context.Result.Should().NotBeNull();
        context.Result?.IsApproved.Should().BeFalse();
        context.PermissionDecisionTrace.Should().Contain("mode-precheck:unknown-mode:unknown(999):deny");
    }

    [Fact]
    public async Task Middleware_UnknownDangerLevel_FailClosedDeniesWithTrace() {
        var classifier = new FixedLevelClassifier((CommandDangerLevel)999);
        await using var middleware = new DangerousCommandProtectionMiddleware(dangerClassifier: classifier);
        var context = CreateContext(PermissionMode.Auto, "probe");
        var nextCalled = false;

        await middleware.InvokeAsync(context, (_, _) => { nextCalled = true; return Task.CompletedTask; }, CancellationToken.None);

        nextCalled.Should().BeFalse("未知危险等级必须 fail-closed 拒绝");
        context.Result.Should().NotBeNull();
        context.Result?.IsApproved.Should().BeFalse();
        context.PermissionDecisionTrace.Should().Contain("risk-dispatch:auto:unknown(999):fail-closed-deny");
    }

    [Theory]
    [InlineData(CommandDangerLevel.Unknown)]
    [InlineData(CommandDangerLevel.LightValidation)]
    [InlineData(CommandDangerLevel.Execution)]
    [InlineData(CommandDangerLevel.Dangerous)]
    public async Task Middleware_Auto_AllLevels_DenyWithTrace(CommandDangerLevel level) {
        await using var middleware = new DangerousCommandProtectionMiddleware(dangerClassifier: new FixedLevelClassifier(level));
        var context = CreateContext(PermissionMode.Auto, "probe");

        await middleware.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().NotBeNull();
        context.Result?.IsApproved.Should().BeFalse();
        var levelKey = PermissionDecisionMatrix.LevelKey(level);
        context.PermissionDecisionTrace.Should().Contain($"risk-dispatch:auto:{levelKey}:deny");
    }

    [Theory]
    [InlineData(CommandDangerLevel.Unknown)]
    [InlineData(CommandDangerLevel.LightValidation)]
    [InlineData(CommandDangerLevel.Execution)]
    public async Task Middleware_Ask_NonDangerousLevels_RequireConfirmation(CommandDangerLevel level) {
        await using var middleware = new DangerousCommandProtectionMiddleware(dangerClassifier: new FixedLevelClassifier(level));
        var context = CreateContext(PermissionMode.Ask, "probe");

        await middleware.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().NotBeNull();
        context.Result?.ConfirmationRequired.Should().BeTrue();
        context.PermissionDecisionTrace.Should().Contain($"risk-dispatch:ask:{PermissionDecisionMatrix.LevelKey(level)}:ask");
    }

    [Fact]
    public async Task Middleware_Plan_LightValidation_AllowsAndAudits() {
        var auditor = new CapturingAuditor();
        await using var middleware = new DangerousCommandProtectionMiddleware(
            dangerClassifier: new FixedLevelClassifier(CommandDangerLevel.LightValidation), auditor: auditor);
        var context = CreateContext(PermissionMode.Plan, "probe");

        await middleware.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().BeNull("Plan 下 LightValidation 放行");
        context.PermissionDecisionTrace.Should().Contain("risk-dispatch:plan:light:allow");
        auditor.Entries.Should().Contain(e => e.Result == "Allowed");
    }

    [Fact]
    public async Task Middleware_Bypass_DangerousRedlineRejects_NonDangerousDelegates() {
        await using var dangerousMiddleware = new DangerousCommandProtectionMiddleware(
            dangerClassifier: new FixedLevelClassifier(CommandDangerLevel.Dangerous));
        var dangerousContext = CreateContext(PermissionMode.Bypass, "probe");
        var dangerousNext = false;
        await dangerousMiddleware.InvokeAsync(dangerousContext, (_, _) => { dangerousNext = true; return Task.CompletedTask; }, CancellationToken.None);
        dangerousNext.Should().BeFalse();
        dangerousContext.Result?.IsApproved.Should().BeFalse();
        dangerousContext.PermissionDecisionTrace.Should().Contain("bypass-redline:dangerous:deny");

        await using var safeMiddleware = new DangerousCommandProtectionMiddleware(
            dangerClassifier: new FixedLevelClassifier(CommandDangerLevel.Execution));
        var safeContext = CreateContext(PermissionMode.Bypass, "probe");
        var safeNext = false;
        await safeMiddleware.InvokeAsync(safeContext, (_, _) => { safeNext = true; return Task.CompletedTask; }, CancellationToken.None);
        safeNext.Should().BeTrue("Bypass 非危险命令交下一层");
        safeContext.Result.Should().BeNull();
        safeContext.PermissionDecisionTrace.Should().Contain("bypass-redline:non-dangerous:delegate");
    }

    private sealed class FixedLevelClassifier(CommandDangerLevel level) : ICommandDangerClassifier {
        public DangerClassificationResult Classify(ShellCommand command) =>
            new(level, CommandRisk.DataModification, "fixed");

        public DangerClassificationResult Classify(string command) =>
            new(level, CommandRisk.DataModification, "fixed");

        public bool IsDangerous(string command) => level == CommandDangerLevel.Dangerous;

        public CommandDangerLevel GetCommandLevel(string commandName) => level;
    }

    private sealed class CapturingAuditor : ICommandExecutionAuditor {
        public List<CommandExecutionAuditEntry> Entries { get; } = [];
        public ValueTask Record(CommandExecutionAuditEntry entry) {
            Entries.Add(entry);
            return default;
        }
    }
}