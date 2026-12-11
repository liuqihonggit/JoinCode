namespace Composition.Tests.Commands;

/// <summary>
/// /vim 命令单元测试 — 覆盖 on/enable 启用(VimEngine.Enable+SetMode(Vim)+按键提示)/
/// off/disable 禁用/无参 toggle(Normal→Vim / Vim→Normal 互斥切换)/
/// status 查询当前模式不切换(TASK065 生产 bug 修复)/服务缺失降级不抛/
/// 大小写别名归一/命令元数据
/// <para>IVimEngine 与 IEditorModeService 经 DI 注入;继承 ToggleCommandBase 三分支骨架</para>
/// </summary>
[Collection("command-output")]
public sealed class VimCommandTest {
    private static (VimCommand Command, Mock<IVimEngine> Engine, Mock<IEditorModeService> ModeService, ChatCommandContext Context) Arrange(
        string arguments = "",
        bool withEngine = true,
        bool withModeService = true,
        EditorMode currentMode = EditorMode.Normal,
        Mock<IConfigurationService>? configService = null) {
        var engine = new Mock<IVimEngine>();
        var modeService = new Mock<IEditorModeService>();
        modeService.Setup(m => m.GetCurrentModeAsync()).ReturnsAsync(currentMode);
        var services = CommandTestHarness.CreateServices(
            configureDi: di => {
                if (withEngine) di.AddSingleton(engine.Object);
                if (withModeService) di.AddSingleton(modeService.Object);
                if (configService is not null) di.AddSingleton(configService.Object);
            });
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new VimCommand(), engine, modeService, context);
    }

    [Fact]
    public async Task Execute_UnknownArg_ShowsUsageWithoutToggling() {
        var (cmd, engine, modeService, context) = Arrange(arguments: "bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知参数: bogus");
        engine.Verify(e => e.Enable(), Times.Never, "未知参数不得静默切换");
        engine.Verify(e => e.Disable(), Times.Never);
        modeService.Verify(m => m.SetMode(It.IsAny<EditorMode>()), Times.Never);
    }

    [Fact]
    public async Task Execute_On_EnablesVimEngineAndSetsMode() {
        var (cmd, engine, modeService, context) = Arrange(arguments: "on");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        engine.Verify(e => e.Enable(), Times.Once, "on 应启用 Vim 引擎");
        modeService.Verify(m => m.SetMode(EditorMode.Vim), Times.Once, "on 应切换编辑模式为 Vim");
        output.Should().Contain("Vim 模式: 已启用");
        output.Should().Contain("使用 hjkl 移动，i 进入插入模式，Esc 返回普通模式");
    }

    [Fact]
    public async Task Execute_EnableAlias_SameAsOn() {
        var (cmd, engine, _, context) = Arrange(arguments: "enable");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Enable(), Times.Once, "enable 别名应映射为开");
        output.Should().Contain("Vim 模式: 已启用");
    }

    [Fact]
    public async Task Execute_Off_DisablesVimEngineAndResetsMode() {
        var (cmd, engine, modeService, context) = Arrange(arguments: "off");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Disable(), Times.Once, "off 应停用 Vim 引擎");
        modeService.Verify(m => m.SetMode(EditorMode.Normal), Times.Once, "off 应恢复标准编辑模式");
        output.Should().Contain("Vim 模式: 已禁用");
    }

    [Fact]
    public async Task Execute_DisableAlias_SameAsOff() {
        var (cmd, engine, _, context) = Arrange(arguments: "disable");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Disable(), Times.Once, "disable 别名应映射为关");
        output.Should().Contain("Vim 模式: 已禁用");
    }

    [Fact]
    public async Task Execute_EmptyArgs_FromNormalMode_TogglesToVim() {
        var (cmd, engine, modeService, context) = Arrange(arguments: "", currentMode: EditorMode.Normal);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Enable(), Times.Once, "当前 Normal 时 toggle 应切到 Vim");
        modeService.Verify(m => m.SetMode(EditorMode.Vim), Times.Once);
        output.Should().Contain("编辑模式: Vim");
    }

    [Fact]
    public async Task Execute_EmptyArgs_FromVimMode_TogglesToNormal() {
        var (cmd, engine, modeService, context) = Arrange(arguments: "", currentMode: EditorMode.Vim);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Disable(), Times.Once, "当前 Vim 时 toggle 应切回 Normal");
        modeService.Verify(m => m.SetMode(EditorMode.Normal), Times.Once);
        output.Should().Contain("编辑模式: Normal (标准 readline 键绑定)");
    }

    [Fact]
    public async Task Execute_OnArg_IsCaseInsensitive() {
        var (cmd, engine, _, context) = Arrange(arguments: "ON");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        engine.Verify(e => e.Enable(), Times.Once, "参数应 ToLowerInvariant 归一匹配");
        output.Should().Contain("Vim 模式: 已启用");
    }

    [Fact]
    public async Task Execute_WithoutServices_StillReportsEnabledWithoutThrow() {
        var (cmd, engine, _, context) = Arrange(arguments: "on", withEngine: false, withModeService: false);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("服务缺失应静默降级而非抛异常");
        output.Should().Contain("Vim 模式: 已启用");
    }

    [Fact]
    public async Task Execute_Toggle_WithoutModeService_FallsBackToNormalDefault() {
        var (cmd, engine, _, context) = Arrange(arguments: "", withModeService: false);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Enable(), Times.Once,
            "编辑模式服务缺失时当前模式按 Normal 默认,toggle 应切到 Vim");
        output.Should().Contain("编辑模式: Vim");
    }

    /// <summary>生产 bug 修复(TASK065 guard 域): /vim status 经 FromValue 解析为 ToggleAction.Status
    /// 落入基类 default 分支,因 NullAction 未覆写(默认 Toggle)误触发 OnToggleAsync 切换模式。
    /// 修复后 status 仅显示当前编辑模式,不触发引擎启停与模式切换。</summary>
    [Fact]
    public async Task Execute_Status_ShowsCurrentModeWithoutToggling() {
        var (cmd, engine, modeService, context) = Arrange(arguments: "status", currentMode: EditorMode.Vim);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Enable(), Times.Never, "status 不应启用 Vim 引擎");
        engine.Verify(e => e.Disable(), Times.Never, "status 不应停用 Vim 引擎");
        modeService.Verify(m => m.SetMode(It.IsAny<EditorMode>()), Times.Never, "status 不应切换编辑模式");
        output.Should().Contain("编辑模式: Vim", "status 应显示当前编辑模式");
    }

    /// <summary>status 参数大小写归一 — 与 on/off 一致按 ToLowerInvariant/OrdinalIgnoreCase 匹配。</summary>
    [Fact]
    public async Task Execute_StatusUppercase_AlsoShowsModeWithoutToggling() {
        var (cmd, engine, modeService, context) = Arrange(arguments: "STATUS", currentMode: EditorMode.Normal);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.Enable(), Times.Never, "STATUS 不应启用 Vim 引擎");
        modeService.Verify(m => m.SetMode(It.IsAny<EditorMode>()), Times.Never, "STATUS 不应切换编辑模式");
        output.Should().Contain("编辑模式: Normal (标准 readline 键绑定)", "STATUS 应显示当前编辑模式");
    }

    [Fact]
    public async Task Execute_On_PersistsEditorModeVim() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync("editorMode", "vim", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var (cmd, _, _, context) = Arrange(arguments: "on", configService: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        config.Verify(c => c.SetAsync("editorMode", "vim", It.IsAny<CancellationToken>()), Times.Once,
            "启动时 native TUI 读 editorMode，/vim on 必须持久化");
        output.Should().NotContain("保存设置失败");
    }

    [Fact]
    public async Task Execute_Toggle_PersistsNewModeWithFailureWarning() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync("editorMode", "vim", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var (cmd, _, _, context) = Arrange(arguments: "", currentMode: EditorMode.Normal, configService: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        config.Verify(c => c.SetAsync("editorMode", "vim", It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("本次生效，但保存设置失败：重启后可能回退");
    }

    [Fact]
    public async Task Execute_Off_PersistsEditorModeDefault() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync("editorMode", "default", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var (cmd, _, _, context) = Arrange(arguments: "off", configService: config);

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        config.Verify(c => c.SetAsync("editorMode", "default", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new VimCommand();
        cmd.Name.Should().Be("vim");
        cmd.Usage.Should().Be("/vim [on|off]");
    }
}
