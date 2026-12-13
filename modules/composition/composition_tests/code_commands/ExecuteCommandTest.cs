namespace Composition.Tests.Commands;

/// <summary>
/// /execute 命令单元测试 — 覆盖示例可用性/成功输出渲染/编译失败不上抛内部调用栈
/// <para>ICodeService 用 Moq 注入；输出经 CommandTestHarness 捕获</para>
/// </summary>
[Collection("command-output")]
public sealed class ExecuteCommandTest {
    private static (ExecuteCommand Command, Mock<ICodeService> Code, ChatCommandContext Context) Arrange(
        string? result = "2",
        Exception? error = null,
        string arguments = "System.Console.WriteLine(1+1);") {
        var code = new Mock<ICodeService>();
        if (error is not null) {
            code.Setup(c => c.ExecuteCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(error);
        } else {
            code.Setup(c => c.ExecuteCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(result ?? string.Empty);
        }

        var services = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = code.Object,
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new ExecuteCommand(), code, context);
    }

    [Fact]
    public async Task Execute_NoArgs_UsesCompilableCSharpExample() {
        var (cmd, code, context) = Arrange(arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("System.Console.WriteLine", "示例必须是可编译的 C#，不能沿用 Python 的 print 语法");
        output.Should().NotContain("print('Hello World')", "旧示例会让用户先吃一屏编译错误");
        code.Verify(c => c.ExecuteCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_Success_RendersResultToTerminal() {
        var (cmd, _, context) = Arrange(result: "2");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("正在执行代码...");
        output.Should().Contain("2", "成功执行的结果必须回到终端；旧实现只写日志");
        output.Should().NotContain("==============", "CodeService 已带结果结构，命令层不能再套一层标题");
    }

    [Fact]
    public async Task Execute_SuccessWithoutOutput_ShowsExplicitCompletion() {
        var (cmd, _, context) = Arrange(result: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("执行完成（无输出）", "空输出不能表现成命令没反应");
    }

    [Fact]
    public async Task Execute_CompilationFailure_ShowsDetailWithoutInternalStackTrace() {
        var inner = new InvalidOperationException("[CMP003] 编译失败:\nProgram.cs(1,1): error CS1002");
        var (cmd, _, context) = Arrange(error: new JoinCode.Abstractions.Exceptions.CodeExecutionException("执行代码失败", inner));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("用户代码编译失败不应中断会话");
        output.Should().Contain("代码执行失败");
        output.Should().Contain("[CMP003]", "应保留可行动的编译错误正文");
        output.Should().NotContain("CodeSandboxService", "不能把内部调用栈倒给用户");
        output.Should().NotContain("at Core.Skills", "不能把内部调用栈倒给用户");
    }
}
