namespace Composition.Tests.Commands;

/// <summary>
/// /review 命令单元测试 — 覆盖空参非交互直跑(gh pr list 模板)/PR 号模板(gh pr view+diff)/
/// 流式输出主路径/LLM 流异常降级/流取消提示
/// <para>ChatService 用 Moq 桩经本地构造 CommandServices 注入(对齐 CompactCommandTest 先例),
/// SendMessageStreamAsync 捕获 prompt 断言模板不变量;测试环境非交互跳过 Dialog 选择器</para>
/// </summary>
[Collection("command-output")]
public sealed class ReviewCommandTest {
    private static async IAsyncEnumerable<string> StreamOf(params string[] chunks) {
        foreach (var chunk in chunks) yield return chunk;
    }

    private static (ReviewCommand Command, Mock<IChatService> Chat, ChatCommandContext Context) Arrange(
        string arguments = "",
        string[]? streamChunks = null,
        Exception? streamError = null,
        IFileSystem? fileSystem = null) {
        var chat = new Mock<IChatService>();
        if (streamError is not null) {
            chat.Setup(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Throws(streamError);
        } else {
            chat.Setup(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string _, CancellationToken _) => StreamOf(streamChunks ?? ["审查意见 A"]));
        }

        var commandServices = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fileSystem ?? TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new ReviewCommand(), chat, context);
    }

    [Fact]
    public async Task Execute_EmptyArgs_NonInteractive_UsesReviewWorkflowLocalDiffPrompt() {
        var (cmd, chat, context) = Arrange(arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("正在审查...");
        chat.Verify(c => c.SendMessageStreamAsync(
            It.Is<string>(p => p.Contains("review_workflow") && p.Contains("git diff")), It.IsAny<CancellationToken>()), Times.Once,
            "无参数非交互默认审查当前分支本地变更，交由审核工作流种子提示引导鱼群");
    }

    [Fact]
    public async Task Execute_WithPrNumber_UsesPrViewAndDiffPrompt() {
        var (cmd, chat, context) = Arrange(arguments: "123");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("正在审查...");
        chat.Verify(c => c.SendMessageStreamAsync(
            It.Is<string>(p => p.Contains("gh pr view 123") && p.Contains("gh pr diff 123")),
            It.IsAny<CancellationToken>()), Times.Once, "PR 号模板应指示 LLM 查看 PR 详情与 diff");
    }

    [Fact]
    public async Task Execute_NumericArg_StillTreatedAsPrNumber() {
        var (cmd, chat, context) = Arrange(arguments: "  42  ");

        var (_, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        chat.Verify(c => c.SendMessageStreamAsync(
            It.Is<string>(p => p.Contains("gh pr view 42")), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_StreamEmitsChunks_PrintsReviewText() {
        var (cmd, chat, context) = Arrange(arguments: "7", streamChunks: ["第一段", "第二段"]);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        chat.Verify(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("正在审查...");
        // SendMessageStreamAsync 只 yield Content 事件、不会自己渲染；命令侧必须把结论打出来（TASK231 真机只见提示）
        output.Should().Contain("第一段第二段");
    }

    [Fact]
    public async Task Execute_StreamEmpty_ShowsActionableHint() {
        var (cmd, _, context) = Arrange(arguments: "7", streamChunks: []);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未生成审查结论");
        output.Should().Contain("/status");
    }

    [Fact]
    public async Task Execute_StreamThrows_ShowsErrorWithExceptionMessage() {
        var (cmd, chat, context) = Arrange(arguments: "9", streamError: new InvalidOperationException("llm down"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("审查异常不应中断会话");
        output.Should().Contain("审查失败");
        output.Should().Contain("llm down");
    }

    [Fact]
    public async Task Execute_StreamCancelled_ShowsCancelledMessage() {
        var (cmd, chat, context) = Arrange(arguments: "9", streamError: new OperationCanceledException());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("审查已取消。");
        output.Should().NotContain("审查失败", "取消应走独立分支而非通用错误分支");
    }

    [Fact]
    public async Task Execute_NonNumericArg_ShowsUsageWithoutCallingChat() {
        var (cmd, chat, context) = Arrange(arguments: "bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("无效 PR 编号: bogus。用法: /review [pr-number] [--fish 3|1]");
        output.Should().NotContain("正在审查...", "参数非法时不能退化成无 PR 号审查");
        chat.Verify(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_WithReviewMd_FlagOn_InjectsRootInstructionsIntoPrompt() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS", "1");
            var fs = TestFileSystem.Current;
            var root = fs.GetCurrentDirectory();
            fs.CreateDirectory(root);
            await fs.WriteAllTextAsync(Path.Combine(root, "REVIEW.md"), "重点检查并发安全与空指针", CancellationToken.None);
            var (cmd, chat, context) = Arrange(arguments: "", fileSystem: fs);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("已加载 REVIEW.md 审查规则");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("## 审查规则（REVIEW.md）") && p.Contains("重点检查并发安全与空指针")),
                It.IsAny<CancellationToken>()), Times.Once, "开启后 /review 提示词应带上 REVIEW.md 规则");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS", prev);
        }
    }

    [Fact]
    public async Task Execute_WithReviewMd_FlagOff_LeavesPromptWithoutReviewInstructions() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS", "0");
            var fs = TestFileSystem.Current;
            var root = fs.GetCurrentDirectory();
            fs.CreateDirectory(root);
            await fs.WriteAllTextAsync(Path.Combine(root, "REVIEW.md"), "重点检查并发安全与空指针", CancellationToken.None);
            var (cmd, chat, context) = Arrange(arguments: "", fileSystem: fs);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().NotContain("已加载 REVIEW.md 审查规则");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("REVIEW.md")),
                It.IsAny<CancellationToken>()), Times.Once, "总开关关闭时提示词不得注入 REVIEW.md");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS", prev);
        }
    }

    [Fact]
    public async Task Execute_WithReviewMd_SubSwitchOff_SkipsThatScope() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS");
        var prevRoot = Environment.GetEnvironmentVariable("JCC_REVIEW_MD_BASE");
        var prevFolder = Environment.GetEnvironmentVariable("JCC_REVIEW_MD_NESTED");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS", "1");
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_BASE", "0");
            var fs = TestFileSystem.Current;
            var root = fs.GetCurrentDirectory();
            fs.CreateDirectory(root);
            await fs.WriteAllTextAsync(Path.Combine(root, "REVIEW.md"), "根规则正文", CancellationToken.None);
            var (cmd, chat, context) = Arrange(arguments: "", fileSystem: fs);

            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("根规则正文") && !p.Contains("REVIEW.md")),
                It.IsAny<CancellationToken>()), Times.Once, "根规则子开关关闭时只列目录级规则，无目录级规则则整块为空");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_INSTRUCTIONS", prevMaster);
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_BASE", prevRoot);
            Environment.SetEnvironmentVariable("JCC_REVIEW_MD_NESTED", prevFolder);
        }
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new ReviewCommand();
        cmd.Name.Should().Be("review");
        cmd.Usage.Should().Be("/review [pr-number] [--fish 3|1]");
        cmd.ExposeToMcp.Should().BeTrue();
    }
}

/// <summary>
/// /analyze 命令参数解包测试 — MCP slash_call 传入 JSON 时必须还原成原始代码文本。
/// </summary>
[Collection("command-output")]
public sealed class AnalyzeCommandTest {
    private static (AnalyzeCommand Command, Mock<ICodeService> Code, ChatCommandContext Context) Arrange(string arguments) {
        var codeService = new Mock<ICodeService>();
        codeService.Setup(c => c.AnalyzeCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("分析结论");
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = codeService.Object,
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        return (new AnalyzeCommand(), codeService, CommandTestHarness.CreateContext(commandServices, arguments: arguments));
    }

    [Fact]
    public async Task Execute_SlashCallJsonArguments_UnwrapsCodeText() {
        var (cmd, codeService, context) = Arrange("{\"code\":\"function test() {}\"}");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("分析结论");
        codeService.Verify(c => c.AnalyzeCodeAsync("function test() {}", It.IsAny<CancellationToken>()), Times.Once,
            "slash_call 的 JSON 参数必须解包成原始代码文本");
    }

    [Fact]
    public async Task Execute_PlainTextArguments_PassesCodeVerbatim() {
        var (cmd, codeService, context) = Arrange("let x = 1;");

        await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        codeService.Verify(c => c.AnalyzeCodeAsync("let x = 1;", It.IsAny<CancellationToken>()), Times.Once);
    }
}
