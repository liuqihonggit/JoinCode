namespace Host.Tests.ChatCommands;

/// <summary>
/// SessionCommand 取值范围测试 — 验证 CrudAction 枚举字面量(ls/rm 等)正确路由
/// 覆盖:list/ls/resume/open/delete/rm/未知子命令
/// 验证目标:Step 3.3 重构后,所有 case 标签能被正确识别,语义保持
/// Console.SetOut/TerminalHelper.SetOut 是进程全局态 — 加入 ConsoleOutput collection 串行执行。
/// </summary>
[Collection("ConsoleOutput")]
public sealed class SessionCommandTests {
    [Fact]
    public void Name_Should_Be_session() {
        var cmd = new SessionCommand();
        cmd.Name.Should().Be("session");
    }

    [Fact]
    public void Description_Should_Not_Be_Empty() {
        var cmd = new SessionCommand();
        cmd.Description.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Usage_Should_Start_With_Slash() {
        var cmd = new SessionCommand();
        cmd.Usage.Should().StartWith("/session");
    }

    [Fact]
    public void IsHidden_Should_Be_False() {
        var cmd = new SessionCommand();
        cmd.IsHidden.Should().BeFalse();
    }

    [Fact]
    public void Aliases_Should_Contain_sessions() {
        var cmd = new SessionCommand();
        cmd.Aliases.Should().Contain("sessions");
    }

    [Fact]
    public async Task Execute_WithListAlias_Ls_Should_Return_Continue() {
        var cmd = new SessionCommand();
        var context = CreateContext("ls");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithListLiteral_List_Should_Return_Continue() {
        var cmd = new SessionCommand();
        var context = CreateContext("list");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithDeleteAlias_Rm_Should_Return_Continue() {
        var cmd = new SessionCommand();
        var context = CreateContext("rm");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithDeleteLiteral_Delete_Should_Return_Continue() {
        var cmd = new SessionCommand();
        var context = CreateContext("delete");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithReservedSubcommand_Resume_Should_Return_Continue() {
        // resume/open 保留字符串(不属于 CrudAction 范围,Step 3.3 决策)
        var cmd = new SessionCommand();
        var context = CreateContext("resume");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithReservedSubcommand_Open_Should_Return_Continue() {
        // resume/open 保留字符串
        var cmd = new SessionCommand();
        var context = CreateContext("open");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithUnknownSubcommand_Should_NotThrow() {
        // default 分支应被触发,不应崩溃
        var cmd = new SessionCommand();
        var context = CreateContext("unknown-action");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_WithEmptyArgs_Should_Return_Continue() {
        // 空 args → 走默认 list 分支
        var cmd = new SessionCommand();
        var context = CreateContext("");

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
    }

    [Theory]
    [InlineData("LIST")]
    [InlineData("Ls")]
    [InlineData("DELETE")]
    [InlineData("Rm")]
    public async Task Execute_WithMixedCaseSubcommand_Should_Be_CaseInsensitive(string subCommand) {
        // CrudActionEnumConstants 字典使用 OrdinalIgnoreCase, 大小写不敏感
        var cmd = new SessionCommand();
        var context = CreateContext(subCommand);

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
    }

    /// <summary>
    /// 红测试: /session list 应调用 ITranscriptService.ListTranscriptsAsync 并显示历史会话列表。
    /// 当前 ShowSessionList 是空壳(只打印固定文本),此测试应失败 — 驱动接入 ITranscriptService。
    /// </summary>
    [Fact]
    public async Task Execute_List_Should_Display_Transcript_Summaries_From_Service() {
        var transcriptMock = new Mock<ITranscriptService>();
        transcriptMock
            .Setup(s => s.ListTranscriptsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TranscriptSummary> {
                new() { SessionId = SessionId.From("sess-a"), CreatedAt = DateTime.UtcNow.AddHours(-2),
                        LastModifiedAt = DateTime.UtcNow.AddHours(-1), MessageCount = 3 },
                new() { SessionId = SessionId.From("sess-b"), CreatedAt = DateTime.UtcNow.AddHours(-5),
                        LastModifiedAt = DateTime.UtcNow.AddHours(-4), MessageCount = 7 },
            });
        transcriptMock
            .Setup(s => s.GetCustomTitleAsync(It.IsAny<SessionId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        transcriptMock
            .Setup(s => s.GetSessionInfoAsync(It.IsAny<SessionId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SessionInfo?)null);

        var fallbackProvider = new ServiceCollection()
            .AddSingleton(transcriptMock.Object)
            .BuildServiceProvider();

        var context = new ChatCommandContext {
            Arguments = "list",
            CancellationToken = CancellationToken.None,
            SessionId = SessionId.From("current-session-id"),
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }, fallbackProvider),
        };

        TerminalHelper.Init();
        var sb = new StringBuilder();
        var originalOut = Console.Out;
        await using var stringWriter = new StringWriter(sb);
        var originalForce = TestEnvironmentDetector.ForceNonInteractive;
        TestEnvironmentDetector.ForceNonInteractive = true;

        try {
            TerminalHelper.SetOut(stringWriter);
            var cmd = new SessionCommand();

            var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

            var output = sb.ToString();
            output.Should().Contain("sess-a");
            output.Should().Contain("sess-b");
            result.ShouldContinue.Should().BeTrue();

            transcriptMock.Verify(
                s => s.ListTranscriptsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()),
                Times.AtLeastOnce);
        } finally {
            TerminalHelper.SetOut(originalOut);
            TestEnvironmentDetector.ForceNonInteractive = originalForce;
        }
    }

    /// <summary>
    /// 红测试: /session resume &lt;id&gt; 应调用 ITranscriptService.LoadTranscriptAsync 加载会话并恢复消息。
    /// 当前 ResumeSession 是空壳(只打印"恢复会话: id"),此测试应失败 — 驱动委托给 ResumeCommand.ResumeSessionAsync。
    /// </summary>
    [Fact]
    public async Task Execute_Resume_WithId_Should_Load_Transcript_And_Restore_Messages() {
        var transcriptMock = new Mock<ITranscriptService>();
        transcriptMock.Setup(s => s.TranscriptExistsAsync(SessionId.From("sess-target"), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        transcriptMock.Setup(s => s.LoadTranscriptAsync(SessionId.From("sess-target"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TranscriptEntry> {
                new() { SessionId = SessionId.From("sess-target"), Role = "user", Content = "你好", Timestamp = DateTime.UtcNow },
                new() { SessionId = SessionId.From("sess-target"), Role = "assistant", Content = "你好，有什么可以帮你？", Timestamp = DateTime.UtcNow },
            });
        transcriptMock.Setup(s => s.GetSessionInfoAsync(SessionId.From("sess-target"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionInfo { Id = "sess-target", ProjectPath = Environment.CurrentDirectory });
        transcriptMock.Setup(s => s.GetCustomTitleAsync(SessionId.From("sess-target"), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        var chatServiceMock = new Mock<IChatService>();
        var fallbackProvider = new ServiceCollection().AddSingleton(transcriptMock.Object).BuildServiceProvider();

        var context = new ChatCommandContext {
            Arguments = "resume sess-target",
            CancellationToken = CancellationToken.None,
            SessionId = SessionId.From("current-session-id"),
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = chatServiceMock.Object,
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }, fallbackProvider),
        };

        TerminalHelper.Init();
        var sb = new StringBuilder();
        var originalOut = Console.Out;
        await using var stringWriter = new StringWriter(sb);
        var originalForce = TestEnvironmentDetector.ForceNonInteractive;
        TestEnvironmentDetector.ForceNonInteractive = true;

        try {
            TerminalHelper.SetOut(stringWriter);
            var cmd = new SessionCommand();

            var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

            transcriptMock.Verify(s => s.LoadTranscriptAsync(SessionId.From("sess-target"), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
            chatServiceMock.Verify(s => s.LoadSessionMessagesAsync(It.IsAny<IReadOnlyList<ApiMessageRecord>>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            TerminalHelper.SetOut(originalOut);
            TestEnvironmentDetector.ForceNonInteractive = originalForce;
        }
    }

    /// <summary>
    /// 红测试: /session delete &lt;id&gt; 应调用 ITranscriptService.DeleteTranscriptAsync 删除会话。
    /// 当前 DeleteSession 是空壳(只打印"已删除会话: id"),此测试应失败 — 驱动接入 ITranscriptService。
    /// </summary>
    [Fact]
    public async Task Execute_Delete_WithId_Should_Call_DeleteTranscriptAsync() {
        var transcriptMock = new Mock<ITranscriptService>();
        transcriptMock.Setup(s => s.TranscriptExistsAsync(SessionId.From("sess-del"), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        transcriptMock.Setup(s => s.DeleteTranscriptAsync(SessionId.From("sess-del"), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var fallbackProvider = new ServiceCollection().AddSingleton(transcriptMock.Object).BuildServiceProvider();

        var context = new ChatCommandContext {
            Arguments = "delete sess-del",
            CancellationToken = CancellationToken.None,
            SessionId = SessionId.From("current-session-id"),
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }, fallbackProvider),
        };

        TerminalHelper.Init();
        var sb = new StringBuilder();
        var originalOut = Console.Out;
        await using var stringWriter = new StringWriter(sb);
        var originalForce = TestEnvironmentDetector.ForceNonInteractive;
        TestEnvironmentDetector.ForceNonInteractive = true;

        try {
            TerminalHelper.SetOut(stringWriter);
            var cmd = new SessionCommand();

            var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

            transcriptMock.Verify(s => s.DeleteTranscriptAsync(SessionId.From("sess-del"), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            TerminalHelper.SetOut(originalOut);
            TestEnvironmentDetector.ForceNonInteractive = originalForce;
        }
    }

    [Fact]
    public async Task Execute_Delete_NonexistentSession_ReportsMissingWithoutClaimingFailure() {
        var transcriptMock = new Mock<ITranscriptService>();
        transcriptMock.Setup(s => s.TranscriptExistsAsync(SessionId.From("sess-missing"), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var fallbackProvider = new ServiceCollection().AddSingleton(transcriptMock.Object).BuildServiceProvider();
        var context = new ChatCommandContext {
            Arguments = "delete sess-missing",
            CancellationToken = CancellationToken.None,
            SessionId = SessionId.From("current-session-id"),
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }, fallbackProvider),
        };

        var output = await ExecuteWithCaptureAsync(context);

        output.Should().Contain("会话不存在: sess-missing");
        output.Should().NotContain("删除失败", "不存在与存在但删除失败是两种事实，不能混为一谈");
        transcriptMock.Verify(s => s.DeleteTranscriptAsync(It.IsAny<SessionId>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>在 TerminalHelper 重定向下执行命令并返回文本输出。</summary>
    private static async Task<string> ExecuteWithCaptureAsync(ChatCommandContext context) {
        TerminalHelper.Init();
        var sb = new StringBuilder();
        var originalOut = Console.Out;
        await using var stringWriter = new StringWriter(sb);
        try {
            TerminalHelper.SetOut(stringWriter);
            await new SessionCommand().ExecuteAsync(context).ConfigureAwait(true);
        } finally {
            TerminalHelper.SetOut(originalOut);
        }
        return sb.ToString();
    }

    [Fact]
    public async Task Execute_Delete_CurrentSession_IsRejectedWithoutDeleting() {
        var transcriptMock = new Mock<ITranscriptService>();
        var fallbackProvider = new ServiceCollection().AddSingleton(transcriptMock.Object).BuildServiceProvider();
        var context = new ChatCommandContext {
            Arguments = "delete current-session-id",
            CancellationToken = CancellationToken.None,
            SessionId = SessionId.From("current-session-id"),
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }, fallbackProvider),
        };

        var output = await ExecuteWithCaptureAsync(context);

        output.Should().Contain("不能删除当前正在使用的会话");
        transcriptMock.Verify(s => s.DeleteTranscriptAsync(It.IsAny<SessionId>(), It.IsAny<CancellationToken>()), Times.Never,
            "当前会话删除必须被拦截");
    }

    [Fact]
    public async Task Execute_Delete_InteractiveHostDeclined_KeepsSession() {
        var transcriptMock = new Mock<ITranscriptService>();
        var fallbackProvider = new ServiceCollection().AddSingleton(transcriptMock.Object).BuildServiceProvider();
        var context = new ChatCommandContext {
            Arguments = "delete sess-other",
            CancellationToken = CancellationToken.None,
            SessionId = SessionId.From("current-session-id"),
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }, fallbackProvider),
            Confirm = _ => false,
            BeginSessionPicker = (_, _) => Task.FromResult<string?>(null),
        };

        var output = await ExecuteWithCaptureAsync(context);

        output.Should().Contain("已取消删除");
        transcriptMock.Verify(s => s.DeleteTranscriptAsync(It.IsAny<SessionId>(), It.IsAny<CancellationToken>()), Times.Never,
            "确认拒绝后不得删除");
    }

    private static ChatCommandContext CreateContext(string arguments) {
        return new ChatCommandContext {
            Arguments = arguments,
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }),
        };
    }
}