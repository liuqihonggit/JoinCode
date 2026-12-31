namespace Hands.Tests.Shell;

/// <summary>
/// ShellClassificationMiddleware 单元测试 — 验证命令分类中间件的结构化诊断
/// </summary>
public class ShellClassificationMiddlewareTests {
    [Fact]
    public void BuildDestructiveCommandDiagnostic_ReturnsCorrectStructure() {
        var diagnostic = ShellClassificationMiddleware.BuildDestructiveCommandDiagnostic(
            "rm -rf /", "Recursive delete", ["DataLoss"]);

        diagnostic.Reason.Should().Be("危险命令检测");
        diagnostic.Details.Should().Contain(d => d.Key == "command" && d.Value == "rm -rf /");
        diagnostic.Details.Should().Contain(d => d.Key == "details" && d.Value == "Recursive delete");
        diagnostic.Details.Should().Contain(d => d.Key == "risks" && d.Value == "DataLoss");
        diagnostic.Suggestions.Should().ContainSingle();
    }

    [Fact]
    public void BuildPathViolationDiagnostic_ReturnsCorrectStructure() {
        var diagnostic = ShellClassificationMiddleware.BuildPathViolationDiagnostic("cat /etc/passwd", "Path outside project");

        diagnostic.Reason.Should().Be("路径违规");
        diagnostic.Details.Should().Contain(d => d.Key == "command" && d.Value == "cat /etc/passwd");
        diagnostic.Suggestions.Should().ContainSingle();
    }

    [Fact]
    public void BuildExcessiveSearchScopeDiagnostic_ReturnsCorrectStructure() {
        var diagnostic = ShellClassificationMiddleware.BuildExcessiveSearchScopeDiagnostic("rg pattern /", "Root path");

        diagnostic.Reason.Should().Be("搜索范围过大");
        diagnostic.Details.Should().Contain(d => d.Key == "command" && d.Value == "rg pattern /");
        diagnostic.Suggestions.Should().HaveCount(3);
    }

    [Fact]
    public void BuildDestructiveCommandFallbackDiagnostic_ReturnsCorrectStructure() {
        var diagnostic = ShellClassificationMiddleware.BuildDestructiveCommandFallbackDiagnostic(
            "rm -rf /", "Recursive delete warning", "High");

        diagnostic.Reason.Should().Be("危险命令检测");
        diagnostic.Details.Should().Contain(d => d.Key == "command" && d.Value == "rm -rf /");
        diagnostic.Details.Should().Contain(d => d.Key == "danger_level" && d.Value == "High");
    }

    private static Mock<ISystemActuator> CreateActuator() {
        var mock = new Mock<ISystemActuator>();
        mock.SetupGet(x => x.Kind).Returns(SystemActuatorKind.Bash);
        mock.SetupGet(x => x.ShellPath).Returns("bash");
        return mock;
    }

    private static ShellClassificationMiddleware CreateDestructiveMiddleware() {
        var classifier = new Mock<ICommandClassifier>();
        classifier.Setup(x => x.Classify(It.IsAny<ShellCommand>(), It.IsAny<string>()))
            .Returns(new CommandClassification(CommandCategory.Destructive, [CommandRisk.FileDeletion], "recursive delete"));
        return new ShellClassificationMiddleware(classifier.Object);
    }

    private static ShellPipelineContext CreateContext(string command, string? confirmed, ArgvHash? hash) => new() {
        Command = command,
        Provider = CreateActuator().Object,
        ConfirmedCommand = confirmed,
        ArgvHash = hash,
    };

    [Fact]
    public async Task InvokeAsync_Destructive_NoConfirm_StillBlocked() {
        await using var sut = CreateDestructiveMiddleware();
        var context = CreateContext("rm -rf ./target", null, null);

        await sut.InvokeAsync(context, static (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().NotBeNull("无确认时 Destructive 必须仍被拦截");
        context.Result!.IsError.Should().BeTrue();
    }

    [Fact]
    public async Task InvokeAsync_Destructive_ValidSecondRound_Defers() {
        await using var sut = CreateDestructiveMiddleware();
        var command = "rm -rf ./target";
        var hash = new ArgvHashNode().ComputeArgvHash(command);
        var context = CreateContext(command, command, hash);

        await sut.InvokeAsync(context, static (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().BeNull("逐字一致 + hash 匹配的第二轮须退让放行");
    }

    [Fact]
    public async Task InvokeAsync_Destructive_HumanApproved_Defers() {
        await using var sut = CreateDestructiveMiddleware();
        var context = CreateContext("rm -rf ./target", null, null);
        using var approval = JoinCode.Abstractions.Security.Permission.PermissionApprovalScope.EnterApprovedOnce();

        await sut.InvokeAsync(context, static (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().BeNull("人类 Ask 批准后外层分类必须退让，避免同一条删除被二次拦截");
    }

    [Fact]
    public async Task InvokeAsync_Destructive_WrongHash_StillBlocked() {
        await using var sut = CreateDestructiveMiddleware();
        var command = "rm -rf ./target";
        var context = CreateContext(command, command, ArgvHash.Parse("#badbad"));

        await sut.InvokeAsync(context, static (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().NotBeNull("错误 hash 不得退让");
        context.Result!.IsError.Should().BeTrue();
    }

    [Fact]
    public async Task InvokeAsync_NonDeletionDestructive_ValidSecondRound_StillBlocked() {
        await using var sut = CreateDestructiveMiddleware();
        var command = "git reset --hard HEAD";
        var hash = new ArgvHashNode().ComputeArgvHash(command);
        var context = CreateContext(command, command, hash);

        await sut.InvokeAsync(context, static (_, _) => Task.CompletedTask, CancellationToken.None);

        context.Result.Should().NotBeNull("非删除命令不得借删除确认码绕过 Destructive 分类");
        context.Result!.IsError.Should().BeTrue();
    }
}

/// <summary>
/// ShellOutputMiddleware 单元测试 — 验证输出中间件的结构化诊断
/// </summary>
public class ShellOutputMiddlewareTests {
    [Fact]
    public void BuildNoExecutionResultDiagnostic_ReturnsCorrectStructure() {
        var diagnostic = ShellOutputMiddleware.BuildNoExecutionResultDiagnostic();

        diagnostic.Reason.Should().Be("无执行结果");
        diagnostic.FormattedMessage.Should().Be("No execution result available");
    }

    [Fact]
    public void BuildInterruptedDiagnostic_ReturnsCorrectStructure() {
        var diagnostic = ShellOutputMiddleware.BuildInterruptedDiagnostic("echo test", -1);

        diagnostic.Reason.Should().Be("命令中断");
        diagnostic.Details.Should().Contain(d => d.Key == "command" && d.Value == "echo test");
        diagnostic.Details.Should().Contain(d => d.Key == "exit_code" && d.Value == "-1");
    }

    [Fact]
    public void BuildCommandFailedDiagnostic_ReturnsCorrectStructure() {
        var diagnostic = ShellOutputMiddleware.BuildCommandFailedDiagnostic("dotnet build", 1);

        diagnostic.Reason.Should().Be("命令执行失败");
        diagnostic.FormattedMessage.Should().Contain("exit code 1");
        diagnostic.Details.Should().Contain(d => d.Key == "exit_code" && d.Value == "1");
        diagnostic.Suggestions.Should().HaveCount(2);
    }
}