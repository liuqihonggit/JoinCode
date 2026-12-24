namespace Composition.Tests.Commands;

/// <summary>
/// /permissions 命令单元测试 — 覆盖 list(规则按模式分组渲染)/add(allow 别名→Auto/ask→Ask/
/// 参数不足/无效模式)/remove(存在/不存在/参数不足)/clear(Confirm 回调 true 清除/回调 false 拒绝/
/// 未注入回调时静态 Dialog 非交互确认拒绝降级)/
/// workspace(列表/添加含信任联动/目录缺失/参数不足/移除/清除)/未知操作
/// <para>断言以 mock 交互为主;L.T 本地化文本仅断言含输入参数的不变量部分</para>
/// <para>clear 确认经 ChatCommandContext.Confirm 回调注入(对齐 CommitCommand 先例),
/// 未注入时降级静态 Dialog.ConfirmAsync — 测试环境非交互恒拒绝</para>
/// </summary>
[Collection("command-output")]
public sealed class PermissionsCommandTest {
    private static AgentPermissionRule CreateRule(string pattern, PermissionMode mode) =>
        new() { AgentPattern = pattern, Mode = mode, Level = PermissionLevel.Execute };

    private static (PermissionsCommand Command, ChatCommandContext Context, IFileSystem Fs) Arrange(
        string arguments,
        Mock<IAgentPermissionManager>? manager = null,
        Mock<IWorkspaceService>? workspace = null,
        Mock<ITrustFolderManager>? trustManager = null,
        Func<string, bool>? confirm = null,
        Mock<IPendingConfirmationResolver>? pendingResolver = null) {
        var fs = TestFileSystem.Current;
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            permissionManager: manager?.Object,
            workspaceService: workspace?.Object,
            configureDi: di => {
                if (trustManager is not null) di.AddSingleton(trustManager.Object);
                if (pendingResolver is not null) di.AddSingleton(pendingResolver.Object);
            });
        var context = CommandTestHarness.CreateContext(services, arguments: arguments, confirm: confirm);
        return (new PermissionsCommand(), context, fs);
    }

    [Fact]
    public async Task Execute_EmptyArgs_ListsRulesGroupedByMode() {
        var manager = new Mock<IAgentPermissionManager>();
        manager.Setup(m => m.ListRulesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AgentPermissionRule> {
                CreateRule("build-agent", PermissionMode.Auto),
                CreateRule("deploy-agent", PermissionMode.Ask),
            });
        var (cmd, context, _) = Arrange("", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.ListRulesAsync(It.IsAny<CancellationToken>()), Times.Once, "空参默认 list 应列出规则");
        output.Should().Contain("build-agent", "Auto 规则的 AgentPattern 应渲染");
        output.Should().Contain("deploy-agent", "Ask 规则的 AgentPattern 应渲染");
    }

    [Fact]
    public async Task Execute_List_ShowsBypassAndUnattendedGroups() {
        var manager = new Mock<IAgentPermissionManager>();
        manager.Setup(m => m.ListRulesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AgentPermissionRule> {
                CreateRule("bypass-agent", PermissionMode.Bypass),
                CreateRule("auto-agent", PermissionMode.Unattended),
            });
        var (cmd, context, _) = Arrange("list", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("bypass-agent", "外部配置写入的 bypass 规则不能从列表消失");
        output.Should().Contain("auto-agent", "外部配置写入的 unattended 规则不能从列表消失");
        output.Should().Contain("[全部放行] (1)");
        output.Should().Contain("[无人值守] (1)");
    }

    [Fact]
    public async Task Execute_ListWithExtraArgs_RejectsWithoutReadingRules() {
        var manager = new Mock<IAgentPermissionManager>();
        var (cmd, context, _) = Arrange("list extra", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /permissions list");
        manager.Verify(m => m.ListRulesAsync(It.IsAny<CancellationToken>()), Times.Never,
            "带多余参数的 list 不应读取规则");
    }

    [Fact]
    public async Task Execute_List_WithoutManager_ShowsWarningWithoutThrow() {
        var (cmd, context, _) = Arrange("list", manager: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("管理器缺失应优雅降级而非抛异常");
        output.Should().NotBeEmpty("管理器缺失应有提示输出");
    }

    [Fact]
    public async Task Execute_Add_WithAllowAlias_CreatesAutoExecuteRule() {
        var manager = new Mock<IAgentPermissionManager>();
        AgentPermissionRule? captured = null;
        manager.Setup(m => m.AddRuleAsync(It.IsAny<AgentPermissionRule>(), It.IsAny<CancellationToken>()))
            .Callback<AgentPermissionRule, CancellationToken>((rule, _) => captured = rule)
            .Returns(Task.CompletedTask);
        var (cmd, context, _) = Arrange("add build-agent allow", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.AddRuleAsync(It.IsAny<AgentPermissionRule>(), It.IsAny<CancellationToken>()), Times.Once);
        captured.Should().NotBeNull();
        Assert.NotNull(captured);
        // "allow" 是 CLI 别名,语义等同 "auto" — PermissionBehavior.Allow → PermissionMode.Auto
        captured.Mode.Should().Be(PermissionMode.Auto);
        captured.Level.Should().Be(PermissionLevel.Execute, "Auto 模式默认 Level=Execute");
        captured.AgentPattern.Should().Be("build-agent");
        output.Should().Contain("build-agent", "成功提示应含规则模式");
        output.Should().Contain("→ allow", "对外展示用户模式名而非内部枚举名 Auto");
    }

    [Fact]
    public async Task Execute_Add_WithAskModeAndDescription_CreatesAskReadRule() {
        var manager = new Mock<IAgentPermissionManager>();
        AgentPermissionRule? captured = null;
        manager.Setup(m => m.AddRuleAsync(It.IsAny<AgentPermissionRule>(), It.IsAny<CancellationToken>()))
            .Callback<AgentPermissionRule, CancellationToken>((rule, _) => captured = rule)
            .Returns(Task.CompletedTask);
        var (cmd, context, _) = Arrange("add deploy-agent ask \"部署前需确认\"", manager: manager);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        captured.Should().NotBeNull();
        Assert.NotNull(captured);
        captured.Mode.Should().Be(PermissionMode.Ask);
        captured.Level.Should().Be(PermissionLevel.Read, "非 Auto 模式默认 Level=Read");
        captured.AgentPattern.Should().Be("deploy-agent");
        captured.Description.Should().Be("部署前需确认", "add 第 4 参数起应合并为描述并去除引号");
    }

    [Fact]
    public async Task Execute_Add_TooFewArgs_ShowsUsageWithoutAdding() {
        var manager = new Mock<IAgentPermissionManager>();
        var (cmd, context, _) = Arrange("add only-pattern", manager: manager);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.AddRuleAsync(It.IsAny<AgentPermissionRule>(), It.IsAny<CancellationToken>()),
            Times.Never, "参数不足时不应添加规则");
    }

    [Fact]
    public async Task Execute_Add_InvalidMode_ShowsErrorWithoutAdding() {
        var manager = new Mock<IAgentPermissionManager>();
        var (cmd, context, _) = Arrange("add agent-x bogus", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.AddRuleAsync(It.IsAny<AgentPermissionRule>(), It.IsAny<CancellationToken>()),
            Times.Never, "无效模式不应添加规则");
        output.Should().Contain("bogus", "错误提示应包含无效的模式名");
    }

    [Fact]
    public async Task Execute_Add_DenyMode_RejectedWithSupportedList() {
        var manager = new Mock<IAgentPermissionManager>();
        var (cmd, context, _) = Arrange("add agent-x deny", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.AddRuleAsync(It.IsAny<AgentPermissionRule>(), It.IsAny<CancellationToken>()),
            Times.Never, "PermissionMode 没有 deny，不能创建无法展示的规则");
        output.Should().Contain("deny");
        output.Should().Contain("allow, ask, plan", "错误提示列出的支持模式必须与实际一致");
        output.Should().NotContain("deny, plan");
    }

    [Fact]
    public async Task Execute_Remove_ExistingRule_RemovesIt() {
        var manager = new Mock<IAgentPermissionManager>();
        manager.Setup(m => m.RemoveRuleAsync("agent-x", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var (cmd, context, _) = Arrange("remove agent-x", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.RemoveRuleAsync("agent-x", It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("agent-x", "移除成功提示应含模式名");
    }

    [Fact]
    public async Task Execute_Remove_MissingRule_ShowsNotFound() {
        var manager = new Mock<IAgentPermissionManager>();
        manager.Setup(m => m.RemoveRuleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var (cmd, context, _) = Arrange("remove agent-x", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("agent-x", "未找到提示应含模式名");
    }

    [Fact]
    public async Task Execute_Remove_TooFewArgs_ShowsUsage() {
        var manager = new Mock<IAgentPermissionManager>();
        var (cmd, context, _) = Arrange("remove", manager: manager);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.RemoveRuleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never, "无模式名时不应发起移除");
    }

    [Fact]
    public async Task Execute_Remove_ExtraArgs_RejectsWithoutRemoving() {
        var manager = new Mock<IAgentPermissionManager>();
        var (cmd, context, _) = Arrange("remove agent-x extra", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.RemoveRuleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never, "多写的 token 不能被静默丢弃后按 agent-x 删除");
        output.Should().Contain("未知参数: extra");
        output.Should().Contain("/permissions remove");
    }

    [Fact]
    public async Task Execute_Clear_WithoutConfirmation_SkipsClearing() {
        var manager = new Mock<IAgentPermissionManager>();
        var (cmd, context, _) = Arrange("clear", manager: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        manager.Verify(m => m.ClearRulesAsync(It.IsAny<CancellationToken>()), Times.Never,
            "非交互环境确认拒绝,不应清空规则");
        output.Should().NotBeEmpty("取消应有提示输出");
    }

    [Fact]
    public async Task Execute_ClearWithExtraArgs_RejectsBeforeConfirmation() {
        var manager = new Mock<IAgentPermissionManager>();
        var confirmed = false;
        var (cmd, context, _) = Arrange(
            "clear extra", manager: manager, confirm: _ => { confirmed = true; return true; });

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /permissions clear");
        confirmed.Should().BeFalse("参数不合法时不应进入清空确认");
        manager.Verify(m => m.ClearRulesAsync(It.IsAny<CancellationToken>()), Times.Never,
            "参数不合法时不应清空规则");
    }

    [Fact]
    public async Task Execute_Clear_WithConfirmCallbackTrue_ClearsRules() {
        var manager = new Mock<IAgentPermissionManager>();
        manager.Setup(m => m.ClearRulesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var confirmedMessages = new List<string>();
        var (cmd, context, _) = Arrange(
            "clear", manager: manager, confirm: msg => { confirmedMessages.Add(msg); return true; });

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        confirmedMessages.Should().ContainSingle("确认回调应被调用一次");
        manager.Verify(m => m.ClearRulesAsync(It.IsAny<CancellationToken>()), Times.Once,
            "确认回调通过后应清空全部权限规则");
    }

    [Fact]
    public async Task Execute_Clear_WithConfirmCallbackFalse_SkipsClearing() {
        var manager = new Mock<IAgentPermissionManager>();
        var confirmedMessages = new List<string>();
        var (cmd, context, _) = Arrange(
            "clear", manager: manager, confirm: msg => { confirmedMessages.Add(msg); return false; });

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        confirmedMessages.Should().ContainSingle("确认回调应被调用一次");
        manager.Verify(m => m.ClearRulesAsync(It.IsAny<CancellationToken>()), Times.Never,
            "确认回调拒绝后不应清空规则");
    }

    [Fact]
    public async Task Execute_Workspace_List_ShowsCurrentDirectory() {
        var fs = TestFileSystem.Current;
        var (cmd, context, _) = Arrange("workspace list");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        var cwd = fs.GetCurrentDirectory();
        output.Should().Contain(cwd, "工作区列表应显示当前工作目录");
    }

    [Fact]
    public async Task Execute_WorkspaceListWithExtraArgs_RejectsWithoutRendering() {
        var workspace = new Mock<IWorkspaceService>();
        var (cmd, context, _) = Arrange("workspace list extra", workspace: workspace);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /permissions workspace list");
        output.Should().NotContain("受信任目录", "参数不合法时不应渲染工作区视图");
    }

    [Fact]
    public async Task Execute_WorkspaceClearWithExtraArgs_RejectsBeforeClearing() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.GetAdditionalDirectories()).Returns([Path.GetTempPath()]);
        var (cmd, context, _) = Arrange("workspace clear extra", workspace: workspace);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /permissions workspace clear");
        workspace.Verify(w => w.Clear(), Times.Never, "参数不合法时不应清空工作区");
    }

    [Fact]
    public async Task Execute_Workspace_Add_ExistingDirectory_AddsAndTrusts() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.AddDirectory(It.IsAny<string>())).Returns(true);
        var trustManager = new Mock<ITrustFolderManager>();
        var dir = Path.Combine(Path.GetTempPath(), "perm-ws-add");
        var (cmd, context, fs) = Arrange(
            $"workspace add {dir}",
            workspace: workspace,
            trustManager: trustManager);
        // 注意:TestFileSystem.Current 每次调用创建新实例,必须用 Arrange 返回的命令侧同一 fs 创建目录
        fs.CreateDirectory(dir);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        var fullPath = Path.GetFullPath(dir);
        workspace.Verify(w => w.AddDirectory(fullPath), Times.Once,
            "应添加 Path.GetFullPath 归一后的目录");
        trustManager.Verify(t => t.Trust(fullPath), Times.Once,
            "添加工作区目录成功时应联动信任该目录");
    }

    [Fact]
    public async Task Execute_Workspace_Add_MissingDirectory_ShowsError() {
        var workspace = new Mock<IWorkspaceService>();
        var (cmd, context, _) = Arrange(
            $"workspace add {Path.Combine(Path.GetTempPath(), "perm-ws-missing")}",
            workspace: workspace);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        workspace.Verify(w => w.AddDirectory(It.IsAny<string>()), Times.Never,
            "目录不存在时不应添加");
        output.Should().Contain("perm-ws-missing");
    }

    [Fact]
    public async Task Execute_Workspace_Add_TooFewArgs_ShowsUsage() {
        var workspace = new Mock<IWorkspaceService>();
        var (cmd, context, _) = Arrange("workspace add", workspace: workspace);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        workspace.Verify(w => w.AddDirectory(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Execute_Workspace_Remove_RemovesDirectory() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.RemoveDirectory(It.IsAny<string>())).Returns(true);
        var dir = Path.Combine(Path.GetTempPath(), "perm-ws-rm");
        var (cmd, context, _) = Arrange($"workspace remove {dir}", workspace: workspace);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        workspace.Verify(w => w.RemoveDirectory(It.Is<string>(p => p == Path.GetFullPath(dir))), Times.Once,
            "移除应使用 Path.GetFullPath 归一后的目录");
    }

    [Fact]
    public async Task Execute_Workspace_Remove_WhenEmpty_ExplainsNoExtraDirectories() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.RemoveDirectory(It.IsAny<string>())).Returns(false);
        workspace.Setup(w => w.GetAdditionalDirectories()).Returns([]);
        var dir = Path.Combine(Path.GetTempPath(), "perm-ws-empty");
        var (cmd, context, _) = Arrange($"workspace remove {dir}", workspace: workspace);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有额外工作目录");
        output.Should().Contain("/permissions workspace remove <path>", "remove 失败时引导应继续指向 remove");
        output.Should().NotContain("目录不在工作区中", "空列表时应说明现状，而不是让用户怀疑路径写错");
    }

    [Fact]
    public async Task Execute_Workspace_Add_QuotedPathWithSpaces_RecognizesDirectory() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.AddDirectory(It.IsAny<string>())).Returns(true);
        var dir = Path.Combine(Path.GetTempPath(), "perm ws space");
        var (cmd, context, fs) = Arrange($"workspace add \"{dir}\"", workspace: workspace);
        fs.CreateDirectory(dir);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        workspace.Verify(w => w.AddDirectory(Path.GetFullPath(dir)), Times.Once,
            "外层引号不能进入路径，否则已存在目录会报不存在");
        output.Should().NotContain("目录不存在");
    }

    [Fact]
    public async Task Execute_Workspace_Add_TellsUserScopeIsSessionOnly() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.AddDirectory(It.IsAny<string>())).Returns(true);
        var dir = Path.Combine(Path.GetTempPath(), "perm-ws-scope");
        var (cmd, context, fs) = Arrange($"workspace add {dir}", workspace: workspace);
        fs.CreateDirectory(dir);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("仅本次会话");
        output.Should().Contain("--remember", "要让目录跨会话保留，必须告诉用户用哪个入口");
    }

    [Fact]
    public async Task Execute_Workspace_Clear_ClearsDirectories() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.GetAdditionalDirectories()).Returns([Path.Combine(Path.GetTempPath(), "perm-ws-clear")]);
        var (cmd, context, _) = Arrange("workspace clear", workspace: workspace);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        workspace.Verify(w => w.Clear(), Times.Once, "clear 应清空额外工作区目录");
        output.Should().Contain("已清除所有额外工作目录");
    }

    [Fact]
    public async Task Execute_Workspace_Clear_EmptyList_ShowsNothingToClear() {
        var workspace = new Mock<IWorkspaceService>();
        workspace.Setup(w => w.GetAdditionalDirectories()).Returns([]);
        var (cmd, context, _) = Arrange("workspace clear", workspace: workspace);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前没有额外工作目录");
        output.Should().NotContain("已清除所有额外工作目录", "空清单不能假报清理成功");
        workspace.Verify(w => w.Clear(), Times.Never, "空清单不需要调用 Clear");
    }

    [Fact]
    public async Task Execute_UnknownAction_ShowsErrorWithActionName() {
        var (cmd, context, _) = Arrange("bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("bogus", "未知操作提示应包含操作名");
    }

    [Fact]
    public async Task Execute_Pending_WithoutResolver_ShowsGracefulGuidance() {
        var (cmd, context, _) = Arrange("pending");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("IPendingConfirmationResolver", "缺少收件箱服务时应说明原因而非抛异常");
    }

    [Fact]
    public async Task Execute_Pending_ListsDeferredTickets() {
        var item = new PendingConfirmationItem {
            Id = "ticket-1",
            AgentId = AgentId.From("agent-bg"),
            ToolName = "Bash",
            Reason = "后台执行需要确认",
            Arguments = new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal) {
                ["command"] = System.Text.Json.JsonSerializer.SerializeToElement("rm -rf build"),
            },
            CreatedAtUtc = DateTime.UtcNow,
            Decision = Task.FromResult(PendingConfirmationDecision.Defer),
        };
        var resolver = new Mock<IPendingConfirmationResolver>();
        resolver.Setup(r => r.ListPending()).Returns([item]);
        var (cmd, context, _) = Arrange("pending list", pendingResolver: resolver);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("ticket-1");
        output.Should().Contain("Bash");
        output.Should().Contain("rm -rf build");
    }

    [Fact]
    public async Task Execute_Pending_ApproveAndDeny_RouteToResolver() {
        var resolver = new Mock<IPendingConfirmationResolver>();
        resolver.Setup(r => r.Resolve(It.IsAny<string>(), It.IsAny<PendingConfirmationDecision>())).Returns(true);
        var (cmd, context, _) = Arrange("pending approve ticket-1", pendingResolver: resolver);
        await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));
        resolver.Verify(r => r.Resolve("ticket-1", PendingConfirmationDecision.Approve), Times.Once);

        var (denyCmd, denyContext, _) = Arrange("pending deny ticket-1", pendingResolver: resolver);
        await CommandTestHarness.CaptureOutputAsync(() => denyCmd.ExecuteAsync(denyContext));
        resolver.Verify(r => r.Resolve("ticket-1", PendingConfirmationDecision.Deny), Times.Once);
    }

    [Fact]
    public async Task Execute_PendingListWithExtraArgs_RejectsWithoutListing() {
        var resolver = new Mock<IPendingConfirmationResolver>();
        var (cmd, context, _) = Arrange("pending list extra", pendingResolver: resolver);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /permissions pending list");
        resolver.Verify(r => r.ListPending(), Times.Never, "参数不合法时不应读取待确认列表");
    }

    [Fact]
    public async Task Execute_PendingApproveAllWithExtraArgs_RejectsWithoutResolving() {
        var resolver = new Mock<IPendingConfirmationResolver>();
        var (cmd, context, _) = Arrange("pending approve-all extra", pendingResolver: resolver);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("/permissions pending");
        resolver.Verify(r => r.ResolveAll(It.IsAny<PendingConfirmationDecision>()), Times.Never,
            "参数不合法时不应批量结算");
    }

    [Fact]
    public async Task Execute_Pending_ApproveAll_RoutesBatch() {
        var resolver = new Mock<IPendingConfirmationResolver>();
        resolver.Setup(r => r.ResolveAll(It.IsAny<PendingConfirmationDecision>())).Returns(2);
        var (cmd, context, _) = Arrange("pending approve-all", pendingResolver: resolver);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("2");
        resolver.Verify(r => r.ResolveAll(PendingConfirmationDecision.Approve), Times.Once);
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new PermissionsCommand();
        cmd.Name.Should().Be("permissions");
        cmd.Usage.Should().StartWith("/permissions");
        cmd.Aliases.Should().Contain("perm", "perm 为 /permissions 的别名");
    }
}
