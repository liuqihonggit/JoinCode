namespace Composition.Tests.Commands;

/// <summary>
/// /room 命令单元测试 — 覆盖「不依赖团队服务也能用的入口」与「参数/状态缺失时的引导」。
/// <para>为什么这样切：这个命令的价值就是让用户不用手写工具参数，所以测试重点在
/// help 可达性、模板生成幂等、以及缺参数时是否给出可抄的用法，而不是重复测底层装配（已由 MeetingAssembler 测试覆盖）。</para>
/// </summary>
[Collection("command-output")]
public sealed class RoomCommandTest {
    private static (RoomCommand Command, ChatCommandContext Context) Arrange(
        string arguments,
        ITeamManager? teamManager = null,
        IFileSystem? fileSystem = null) {
        var services = CommandTestHarness.CreateServices(
            configureDi: di => {
                if (fileSystem is not null) {
                    di.AddSingleton(fileSystem);
                }
                if (teamManager is not null) {
                    di.AddSingleton(teamManager);
                }
            });
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new RoomCommand(), context);
    }

    [Fact]
    public async Task Help_WorksWithoutTeamService() {
        // 容器没装配 agents 子系统时，用户至少得能看到用法，否则只会收到一句「服务未初始化」。
        var (cmd, context) = Arrange("help");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("/room init");
        output.Should().Contain("/room new");
        output.Should().Contain("/room rejoin");
        output.Should().Contain("/room topup");
        output.Should().Contain("JCC_TEAM_ROUND_ROBIN=1");
    }

    [Fact]
    public async Task Help_WithExtraArgs_RejectsInsteadOfSilentlyIgnoring() {
        var (cmd, context) = Arrange("help extra");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("多余参数: extra");
        output.Should().Contain("用法: /room help");
        output.Should().NotContain("/room init", "参数不合法时不应继续打印整页帮助");
    }

    [Fact]
    public async Task Init_WithExtraArgs_RejectsBeforeWritingTemplate() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var expected = System.IO.Path.GetFullPath(System.IO.Path.Combine(".jcc", "meeting.json"));
        var (cmd, context) = Arrange("init extra", fileSystem: fs);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("多余参数: extra");
        output.Should().Contain("用法: /room init");
        fs.FileExists(expected).Should().BeFalse("参数不合法时不能顺手写模板");
    }

    [Fact]
    public async Task Out_WithExtraArgs_RejectsWithUsage() {
        var (cmd, context) = Arrange("out extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("多余参数: extra");
        output.Should().Contain("用法: /room out");
    }

    [Fact]
    public async Task New_WithExtraArgs_RejectsBeforeReadingConfig() {
        var (cmd, context) = Arrange("new a b", teamManager: new Mock<ITeamManager>().Object);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("多余参数: b");
        output.Should().Contain("用法: /room new [路径]");
    }

    [Fact]
    public async Task New_UnknownProvider_RejectedBeforeAssembling() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(".jcc", "meeting.json"));
        fs.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? ".jcc");
        await fs.WriteAllTextAsync(path, """
            {
              "meeting_name": "坏供应商会议",
              "speaking_mode": "free_chat",
              "budget_usd": 1,
              "members": [
                {
                  "id": "alice",
                  "provider": "bogus",
                  "model": "some-model",
                  "endpoint": "https://example.com/v1",
                  "api_key_env": "DEEPSEEK_API_KEY"
                }
              ]
            }
            """);
        var teamManager = new Mock<ITeamManager>();
        var (cmd, context) = Arrange("new", teamManager: teamManager.Object, fileSystem: fs);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("members[0].provider");
        output.Should().Contain("bogus");
        teamManager.Verify(m => m.CreateTeamAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<List<string>>(), It.IsAny<CancellationToken>()), Times.Never,
            "未知供应商不能先建团队再等下一回合炸");
    }

    [Fact]
    public async Task Init_WritesTemplateWithMeetingName() {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var expected = System.IO.Path.GetFullPath(System.IO.Path.Combine(".jcc", "meeting.json"));
        var (cmd, context) = Arrange("init", fileSystem: fs);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        fs.FileExists(expected).Should().BeTrue("模板应写到工作区 .jcc/meeting.json");
        var text = await fs.ReadAllTextAsync(expected);
        text.Should().Contain("\"meeting_name\"");
        text.Should().Contain("api_key_env", "模板必须示范「只写环境变量名」");
        output.Should().Contain("已生成模板");
        output.Should().Contain("JCC_TEAM_ROUND_ROBIN=1", "模板默认 round_robin，下一步必须交代这个开关");
        output.Should().Contain("free_chat", "不想设开关的用户要知道可以换成自由聊天");
    }

    [Fact]
    public async Task Init_WhenTemplateExists_DoesNotOverwrite() {
        // 模板是用户自己改过的配置，静默覆盖等于删他的成员表。
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(".jcc", "meeting.json"));
        fs.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? ".jcc");
        await fs.WriteAllTextAsync(path, "{ \"meeting_name\": \"我自己的配置\" }");
        var (cmd, context) = Arrange("init", fileSystem: fs);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        var text = await fs.ReadAllTextAsync(path);
        text.Should().Contain("我自己的配置", "已存在时不得覆盖");
        output.Should().Contain("模板已存在");
        output.Should().Contain("改名备份", "建议重生成时应引导备份，而不是让用户直接删除配置");
        output.Should().NotContain("请先删掉");
    }

    [Fact]
    public async Task UnknownAction_ShowsUsage() {
        var (cmd, context) = Arrange("open", teamManager: Mock.Of<ITeamManager>());

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知子命令");
        output.Should().Contain("/room init");
    }

    [Fact]
    public async Task Model_WithTooFewArgs_ShowsUsage() {
        var (cmd, context) = Arrange("model", teamManager: Mock.Of<ITeamManager>());

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用法: /room model");
        output.Should().Contain("--endpoint", "用法里要带可选参数写法，否则用户不知道端点怎么改");
    }

    [Theory]
    [InlineData("--endpoint", "--endpoint 需要一个 URL")]
    [InlineData("--provider", "--provider 需要一个协议名")]
    public async Task Model_FlagWithoutValue_ShowsErrorWithoutApplying(string flag, string expected) {
        await using var fs = new IO.FileSystem.InMemoryFileSystem();
        var manager = new Mock<ITeamManager>();
        manager.Setup(m => m.GetTeamAsync(TeamId.From("team_x"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeamInfo { TeamId = TeamId.From("team_x"), TeamName = "测试会" });
        await RoomSession.SaveAsync(fs, TeamId.From("team_x"), CancellationToken.None);
        try {
            var (cmd, context) = Arrange($"model alice deepseek-chat {flag}", teamManager: manager.Object, fileSystem: fs);

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            output.Should().Contain(expected);
            manager.Verify(m => m.SetMemberModelAsync(
                It.IsAny<TeamId>(), It.IsAny<AgentId>(), It.IsAny<ModelRef?>(), It.IsAny<CancellationToken>()), Times.Never,
                "缺值的旗标不能当「不修改」继续提交并报成功");
        } finally {
            await RoomSession.ClearAsync(null, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Who_WithoutCurrentRoom_GivesGuide() {
        await RoomSession.ClearAsync(null, CancellationToken.None);
        var (cmd, context) = Arrange("who", teamManager: Mock.Of<ITeamManager>());

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("还没进入聊天室", "没进房间时应指向 /room 或 /room ls，而不是抛异常");
    }
}
