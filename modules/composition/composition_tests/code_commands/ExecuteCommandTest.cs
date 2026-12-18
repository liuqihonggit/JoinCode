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
    public async Task Execute_JsonOrQuotedArguments_UnwrapsCodeBeforeExecuting() {
        var (cmd, code, context) = Arrange(arguments: "{\"code\":\"System.Console.WriteLine(1);\"}");

        await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
        code.Verify(c => c.ExecuteCodeAsync("System.Console.WriteLine(1);", It.IsAny<CancellationToken>()), Times.Once,
            "slash_call JSON 参数应解包成 C# 代码，而不是把 JSON 原文交给沙箱");

        var (quotedCmd, quotedCode, quotedContext) = Arrange(arguments: "\"System.Console.WriteLine(2);\"");
        await CommandTestHarness.CaptureOutputAsync(() => quotedCmd.ExecuteAsync(quotedContext));
        quotedCode.Verify(c => c.ExecuteCodeAsync("System.Console.WriteLine(2);", It.IsAny<CancellationToken>()), Times.Once,
            "外层引号是 shell 分隔符，不应进入编译器");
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

    /// <summary>
    /// 真机（TASK231）：编译失败的正文混着 MSBuild 还原行、沙箱临时目录、重复错误摘要与耗时统计，
    /// 用户要的那一行 error CSxxxx 被埋在中间。只保留摘要码 + 错误行。
    /// </summary>
    [Fact]
    public async Task Execute_CompilationFailure_DropsMsBuildNoise() {
        // 沙箱临时目录按平台构造（Linux CI 也要能过 JCC1018）
        var sandboxDir = Path.Combine(Path.GetTempPath(), "csharp_sandbox_ab12");
        var programFile = Path.Combine(sandboxDir, "Program.cs");
        var projectFile = Path.Combine(sandboxDir, "Sandbox.csproj");
        var compileOutput =
            "[CMP003] 编译失败:\n" +
            "  正在确定要还原的项目…\n" +
            "  所有项目均是最新的，无法还原。\n" +
            $"{programFile}(1,1): error CS0103: 当前上下文中不存在名称“Console” [{projectFile}]\n" +
            $"{programFile}(1,1): error CS0103: 当前上下文中不存在名称“Console” [{projectFile}]\n" +
            "  0 个警告\n" +
            "  1 个错误\n" +
            "  已用时间 00:00:02.31\n";
        var inner = new InvalidOperationException(compileOutput);
        var (cmd, _, context) = Arrange(error: new JoinCode.Abstractions.Exceptions.CodeExecutionException("执行代码失败", inner));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("Program.cs(1,1): error CS0103: 当前上下文中不存在名称“Console”");
        output.Should().Contain("[CMP003]");
        output.Should().NotContain("正在确定要还原的项目", "还原日志对用户没有信息量");
        output.Should().NotContain("已用时间", "耗时统计不该出现在用户输出里");
        output.Should().NotContain("csharp_sandbox_ab12", "沙箱临时目录属于内部实现细节");
    }

    /// <summary>
    /// 真机（TASK231）：编译失败实际走的是「结果字符串」而不是异常 ——
    /// CodeSandboxMiddleware 把 InvalidOperationException 折成 `代码执行失败: [CMP003] …` 返回，
    /// 命令层按普通结果打印，于是整段 MSBuild 输出照样糊到终端。
    /// </summary>
    [Fact]
    public async Task Execute_CompilationFailureReturnedAsResult_StillDropsMsBuildNoise() {
        var sandboxDir = Path.Combine(Path.GetTempPath(), "csharp_sandbox_cd34");
        var programFile = Path.Combine(sandboxDir, "Program.cs");
        var projectFile = Path.Combine(sandboxDir, "Sandbox.csproj");
        var result = "代码执行失败: [CMP003] 编译失败:\n" +
            "  正在确定要还原的项目…\n" +
            $"{programFile}(1,9): error CS0029: 无法将类型“string”隐式转换为“int” [{projectFile}]\n" +
            "\n生成失败。\n\n" +
            $"{programFile}(1,9): error CS0029: 无法将类型“string”隐式转换为“int” [{projectFile}]\n" +
            "    0 个警告\n    1 个错误\n\n已用时间 00:00:01.01\n";
        var (cmd, _, context) = Arrange(result: result);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("Program.cs(1,9): error CS0029: 无法将类型“string”隐式转换为“int”");
        output.Should().Contain("[CMP003]", "摘要码在「代码执行失败: [CMP003] …」这一行里，也要保留");
        output.Should().NotContain("正在确定要还原的项目");
        output.Should().NotContain("csharp_sandbox_cd34");
        output.Split("error CS0029").Length.Should().Be(2, "重复的错误摘要要合并成一条");
    }
}
