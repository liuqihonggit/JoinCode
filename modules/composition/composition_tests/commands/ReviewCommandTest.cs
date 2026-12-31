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
        IFileSystem? fileSystem = null,
        IGitCommandRunner? gitRunner = null) {
        var chat = new Mock<IChatService>();
        if (streamError is not null) {
            chat.Setup(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Throws(streamError);
        } else {
            chat.Setup(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string _, CancellationToken _) => StreamOf(streamChunks ?? ["审查意见 A"]));
        }

        var services = new ServiceCollection();
        if (gitRunner is not null)
            services.AddSingleton(gitRunner);
        var commandServices = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fileSystem ?? TestFileSystem.Current,
            ServiceProvider = services.BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new ReviewCommand(), chat, context);
    }

    /// <summary>分支栈桩：当前分支 feat-b，first-parent 装饰依次落在 feat-a 与 main（w1 与 main 同提交，验证同提交分支不算层）。</summary>
    private static Mock<IGitCommandRunner> CreateStackRunner(string current = "feat-b", string locals = "main\nfeat-a\nfeat-b\nw1\n")
        => CreateStackRunner(current, locals, $"HEAD -> {current}, {current}, origin/{current}\n\n", "\nfeat-a\n\nmain, w1\n");

    private static Mock<IGitCommandRunner> CreateStackRunner(string current, string locals, string headDecor, string restDecor) {
        var runner = new Mock<IGitCommandRunner>();
        runner.Setup(r => r.ExecuteAsync("rev-parse --abbrev-ref HEAD", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = true, ExitCode = 0, Output = current + "\n" });
        runner.Setup(r => r.ExecuteAsync("for-each-ref --format=%(refname:short) refs/heads", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = true, ExitCode = 0, Output = locals });
        runner.Setup(r => r.ExecuteAsync("log --first-parent -n 2000 --format=%D", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = true, ExitCode = 0, Output = headDecor + restDecor });
        runner.Setup(r => r.ExecuteAsync("symbolic-ref --short refs/remotes/origin/HEAD", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = false, ExitCode = 1, Output = string.Empty });
        return runner;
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
        output.Should().Contain("无效 PR 编号: bogus。用法: /review [pr-number] [--fish 3|1] [--stack] [--comment]");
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
    public async Task Execute_StackFlag_SwitchOn_InjectsStackPromptWithPerLayerDiffCommands() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "1");
            var (cmd, chat, context) = Arrange(arguments: "--stack", gitRunner: CreateStackRunner().Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("已检测到分支栈：main → feat-a → feat-b");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("## 分支栈审查（--stack）")
                    && p.Contains("git diff main...feat-a")
                    && p.Contains("git diff feat-a...feat-b")
                    && p.Contains("按分支分组")),
                It.IsAny<CancellationToken>()), Times.Once, "开启 --stack 后提示词应给出每层相对基线的 diff 命令并要求按分支分组");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prev);
        }
    }

    [Fact]
    public async Task Execute_StackFlag_SwitchOff_LeavesPromptWithoutStackBlock() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "0");
            var runner = CreateStackRunner();
            var (cmd, chat, context) = Arrange(arguments: "--stack", gitRunner: runner.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().NotContain("已检测到分支栈");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("分支栈")), It.IsAny<CancellationToken>()), Times.Once, "总开关关闭时 --stack 不得改动提示词");
            runner.Verify(r => r.ExecuteAsync(It.IsAny<string>(), It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()), Times.Never,
                "总开关关闭时不应调用 git 解析分支栈");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prev);
        }
    }

    [Fact]
    public async Task Execute_StackFlag_SubSwitchOff_SkipsStackBlock() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        var prevChain = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_CHAIN");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "1");
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_CHAIN", "0");
            var (cmd, chat, context) = Arrange(arguments: "--stack", gitRunner: CreateStackRunner().Object);

            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("分支栈")), It.IsAny<CancellationToken>()), Times.Once, "分支栈子开关关闭时 --stack 不生效");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prevMaster);
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_CHAIN", prevChain);
        }
    }

    [Fact]
    public async Task Execute_StackFlag_NoEarlierLayer_SaysSoAndReviewsCurrentBranch() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "1");
            var solo = CreateStackRunner("main", "main\n", "HEAD -> main, main\n", "\n");
            var (cmd, chat, context) = Arrange(arguments: "--stack", gitRunner: solo.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("未检测到分支栈");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("## 分支栈审查")), It.IsAny<CancellationToken>()), Times.Once, "无更早层时退回单分支审查提示词");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prev);
        }
    }

    [Fact]
    public async Task Execute_StackFlag_WithPrNumber_ShowsUsageWithoutCallingChat() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "1");
            var (cmd, chat, context) = Arrange(arguments: "123 --stack", gitRunner: CreateStackRunner().Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("--stack 仅支持本地当前分支");
            chat.Verify(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prev);
        }
    }

    [Fact]
    public async Task Execute_CommentFlag_SwitchOn_InjectsPrCommentBlock() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "1");
            var (cmd, chat, context) = Arrange(arguments: "--comment");

            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("## 评论到 PR（--comment）") && p.Contains("gh pr view") && p.Contains("pulls/<number>/comments")),
                It.IsAny<CancellationToken>()), Times.Once, "开启 --comment 后提示词应指示把每条发现发到所属分支的 PR");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prev);
        }
    }

    [Fact]
    public async Task Execute_CommentFlag_SubSwitchOffOrMasterOff_SkipsCommentBlock() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        var prevPost = Environment.GetEnvironmentVariable("JCC_REVIEW_COMMENT_POST");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "1");
            Environment.SetEnvironmentVariable("JCC_REVIEW_COMMENT_POST", "0");
            var (cmd, chat, context) = Arrange(arguments: "--comment");
            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("评论到 PR")), It.IsAny<CancellationToken>()), Times.Once, "评论子开关关闭时 --comment 不生效");

            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "0");
            Environment.SetEnvironmentVariable("JCC_REVIEW_COMMENT_POST", "1");
            var (cmdOff, chatOff, contextOff) = Arrange(arguments: "--comment");
            await CommandTestHarness.CaptureOutputAsync(() => cmdOff.ExecuteAsync(contextOff));
            chatOff.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("评论到 PR")), It.IsAny<CancellationToken>()), Times.Once, "总开关关闭时 --comment 不生效");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prevMaster);
            Environment.SetEnvironmentVariable("JCC_REVIEW_COMMENT_POST", prevPost);
        }
    }

    [Fact]
    public async Task Execute_StackAndComment_AppendsBothBlocks() {
        var prev = Environment.GetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT");
        try {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", "1");
            var (cmd, chat, context) = Arrange(arguments: "--stack --comment", gitRunner: CreateStackRunner().Object);

            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("## 分支栈审查（--stack）") && p.Contains("## 评论到 PR（--comment）")),
                It.IsAny<CancellationToken>()), Times.Once, "--stack 与 --comment 同时开启时两块都进入提示词");
        } finally {
            Environment.SetEnvironmentVariable("JCC_REVIEW_STACK_COMMENT", prev);
        }
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new ReviewCommand();
        cmd.Name.Should().Be("review");
        cmd.Usage.Should().Be("/review [pr-number] [--fish 3|1] [--stack] [--comment]");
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
