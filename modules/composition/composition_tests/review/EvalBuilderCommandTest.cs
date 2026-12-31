namespace Composition.Tests.Commands;

/// <summary>
/// /eval-builder 命令单元测试 — 对齐 Claude Code 2.1.347：
/// 用法/参数校验、总开关未开提示、gh 采样已合并 PR、基线 REVIEW.md 注入、子开关关闭降级、流式输出与异常降级。
/// </summary>
[Collection("command-output")]
public sealed class EvalBuilderCommandTest {
    private static async IAsyncEnumerable<string> StreamOf(params string[] chunks) {
        foreach (var chunk in chunks) yield return chunk;
    }

    private static async Task<(EvalBuilderCommand Command, Mock<IChatService> Chat, Mock<IGitHubCommandRunner> Gh, ChatCommandContext Context)> Arrange(
        string arguments = "",
        string[]? streamChunks = null,
        Exception? streamError = null,
        bool withGh = true,
        bool ghSucceeds = true,
        string? reviewMd = null) {
        var chat = new Mock<IChatService>();
        if (streamError is not null) {
            chat.Setup(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Throws(streamError);
        } else {
            chat.Setup(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string _, CancellationToken _) => StreamOf(streamChunks ?? ["评测结论"]));
        }

        var gh = new Mock<IGitHubCommandRunner>();
        gh.Setup(g => g.ListPrsAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ghSucceeds
                ? new PrListResult {
                    Success = true,
                    Items = [
                        new PrListItem { Number = "101", Title = "标题一", Branch = "feat-a" },
                        new PrListItem { Number = "102", Title = "标题二", Branch = "feat-b" },
                    ],
                }
                : new PrListResult { Success = false, Error = "gh not logged in" });

        var fs = TestFileSystem.Current;
        if (reviewMd is not null) {
            var root = fs.GetCurrentDirectory();
            fs.CreateDirectory(root);
            await fs.WriteAllTextAsync(System.IO.Path.Combine(root, "REVIEW.md"), reviewMd, CancellationToken.None);
        }

        var services = new ServiceCollection();
        if (withGh) services.AddSingleton(gh.Object);
        var commandServices = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fs,
            ServiceProvider = services.BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new EvalBuilderCommand(), chat, gh, context);
    }

    [Fact]
    public async Task Execute_HelpFlag_ShowsUsageWithoutCallingChat() {
        var (cmd, chat, _, context) = await Arrange(arguments: "--help");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /eval-builder [--limit 5]");
        chat.Verify(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("--limit 0", "无效的 --limit 取值: 0")]
    [InlineData("--limit=21", "无效的 --limit 取值: 21")]
    [InlineData("--limit", "--limit 缺少取值")]
    [InlineData("--bogus", "未知参数: --bogus")]
    public async Task Execute_InvalidArguments_ShowsUsageWithoutCallingChat(string arguments, string expected) {
        var (cmd, chat, _, context) = await Arrange(arguments: arguments);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain(expected);
        output.Should().Contain("用法: /eval-builder [--limit 5]");
        chat.Verify(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_MasterOff_ShowsDisabledHintWithoutCallingChat() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "0");
            var (cmd, chat, gh, context) = await Arrange();

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("/eval-builder 未开启");
            chat.Verify(c => c.SendMessageStreamAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            gh.Verify(g => g.ListPrsAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }

    [Fact]
    public async Task Execute_MasterOn_SamplesMergedPrsAndInjectsBaselineIntoPrompt() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            var (cmd, chat, gh, context) = await Arrange(reviewMd: "基线规则：检查空指针");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("已采样 2 个已合并 PR");
            output.Should().Contain("已载入仓库根 REVIEW.md 作为基线");
            gh.Verify(g => g.ListPrsAsync(null, "merged", 5, It.IsAny<CancellationToken>()), Times.Once, "默认采样最近 5 个已合并 PR");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("#101 标题一（branch: feat-a）")
                    && p.Contains("基线规则：检查空指针")
                    && p.Contains("## 执行步骤")
                    && p.Contains(".jcc/eval-builder/REVIEW.candidate.md")),
                It.IsAny<CancellationToken>()), Times.Once, "提示词应带上采样 PR、基线 REVIEW.md 与候选规则落盘位置");
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }

    [Fact]
    public async Task Execute_LimitArg_IsForwardedToGhSampling() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            var (cmd, _, gh, context) = await Arrange(arguments: "--limit 3");

            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            gh.Verify(g => g.ListPrsAsync(null, "merged", 3, It.IsAny<CancellationToken>()), Times.Once);
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }

    [Fact]
    public async Task Execute_HistorySwitchOff_SkipsGhSampling() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        var prevHistory = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER_HISTORY");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER_HISTORY", "0");
            var (cmd, chat, gh, context) = await Arrange();

            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            gh.Verify(g => g.ListPrsAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("未提供样本") && p.Contains("gh pr list --state merged")), It.IsAny<CancellationToken>()), Times.Once,
                "采样子开关关闭时提示模型自行取样本");
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prevMaster);
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER_HISTORY", prevHistory);
        }
    }

    [Fact]
    public async Task Execute_BaselineSwitchOff_SkipsReviewMdInjection() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        var prevBaseline = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER_BASELINE");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER_BASELINE", "0");
            var (cmd, chat, _, context) = await Arrange(reviewMd: "基线规则：检查空指针");

            await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => !p.Contains("基线规则：检查空指针") && p.Contains("仓库根没有 REVIEW.md")),
                It.IsAny<CancellationToken>()), Times.Once, "基线子开关关闭时不注入 REVIEW.md 正文");
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prevMaster);
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER_BASELINE", prevBaseline);
        }
    }

    [Fact]
    public async Task Execute_GhFails_StillBuildsPromptWithSelfSamplingHint() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            var (cmd, chat, _, context) = await Arrange(ghSucceeds: false);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("未取到历史 PR 样本");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("未提供样本")), It.IsAny<CancellationToken>()), Times.Once);
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }

    [Fact]
    public async Task Execute_NoGhRunner_StillBuildsPromptWithSelfSamplingHint() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            var (cmd, chat, _, context) = await Arrange(withGh: false);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("未找到 GitHub 命令执行器");
            chat.Verify(c => c.SendMessageStreamAsync(
                It.Is<string>(p => p.Contains("未提供样本")), It.IsAny<CancellationToken>()), Times.Once);
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }

    [Fact]
    public async Task Execute_StreamEmpty_ShowsActionableHint() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            var (cmd, _, _, context) = await Arrange(streamChunks: []);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("未生成评测结论");
            output.Should().Contain("/status");
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }

    [Fact]
    public async Task Execute_StreamThrows_ShowsErrorAndCancelledSeparately() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            var (cmd, _, _, context) = await Arrange(streamError: new InvalidOperationException("llm down"));
            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
            output.Should().Contain("评测构建失败");
            output.Should().Contain("llm down");

            var (cancelled, _, _, cancelledContext) = await Arrange(streamError: new OperationCanceledException());
            var (_, cancelledOutput) = await CommandTestHarness.CaptureOutputAsync(() => cancelled.ExecuteAsync(cancelledContext));
            cancelledOutput.Should().Contain("评测构建已取消。");
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }

    [Fact]
    public async Task Execute_StreamChunks_PrintsResultAndCreatesScratchDirectory() {
        var prev = Environment.GetEnvironmentVariable("JCC_EVAL_BUILDER");
        try {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", "1");
            var (cmd, _, _, context) = await Arrange(streamChunks: ["对比", "报告"]);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("正在构建审查评测...");
            output.Should().Contain("对比报告");
            var fs = context.GetCommandServices().FileSystem;
            fs.DirectoryExists(System.IO.Path.Combine(fs.GetCurrentDirectory(), ".jcc", "eval-builder")).Should().BeTrue("候选规则目录应预先建好");
        } finally {
            Environment.SetEnvironmentVariable("JCC_EVAL_BUILDER", prev);
        }
    }
}
