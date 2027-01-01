namespace Composition.Tests.Commands;

/// <summary>
/// /plugin 命令单元测试 — 覆盖 list(管理器缺失/空列表/工作流+外部插件渲染)/install(缺参用法/路径不存在/
/// 安装成功/自动加载列表持久化)/uninstall(缺参/未加载/成功/失败)/enable+disable(disabled 列表 JSON 双向持久化/
/// 幂等提示/配置服务缺失静默)/未知操作
/// <para>IPluginManager 经本地构造 CommandServices 注入;IConfigurationService 经 DI 注入</para>
/// </summary>
[Collection("command-output")]
public sealed class PluginCommandTest {
    private static (PluginCommand Command, Mock<IPluginManager> Manager, Mock<IConfigurationService> Config, IFileSystem Fs, ChatCommandContext Context) Arrange(
        string arguments = "",
        Mock<IPluginManager>? managerOverride = null,
        Mock<IConfigurationService>? configOverride = null,
        IFileSystem? fileSystem = null,
        IGitCommandRunner? gitRunner = null) {
        var manager = managerOverride ?? new Mock<IPluginManager>();
        if (managerOverride is null) {
            manager.Setup(m => m.LoadedWorkflowPluginNames).Returns([]);
            manager.Setup(m => m.LoadedExternalPluginNames).Returns([]);
        }
        var config = configOverride ?? new Mock<IConfigurationService>();
        var services = new ServiceCollection();
        services.AddSingleton(config.Object);
        if (gitRunner is not null) services.AddSingleton(gitRunner);
        var fs = fileSystem ?? TestFileSystem.Current;
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fs,
            ServiceProvider = services.BuildServiceProvider(),
            PluginManager = manager.Object,
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new PluginCommand(), manager, config, fs, context);
    }

    [Fact]
    public async Task Execute_ListWithoutManager_ShowsManagerUninitialized() {
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: "list");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new PluginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("插件管理器未初始化");
    }

    [Fact]
    public async Task Execute_ListWithoutPlugins_ShowsEmptyHint() {
        var (cmd, _, _, _, context) = Arrange(arguments: "");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("当前无已加载的插件");
        output.Should().Contain("使用 /plugin install <exe-path> 安装插件");
    }

    [Fact]
    public async Task Execute_ListWithExtraArgs_RejectedWithoutReadingPlugins() {
        var (cmd, manager, _, _, context) = Arrange(arguments: "list extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /plugin list");
        manager.Verify(m => m.LoadedWorkflowPluginNames, Times.Never,
            "参数错误时不应读取插件列表");
    }

    [Fact]
    public async Task Execute_ListWithPlugins_RendersWorkflowAndExternalPlugins() {
        var manager = new Mock<IPluginManager>();
        manager.Setup(m => m.LoadedWorkflowPluginNames).Returns(new List<string> { "wf-a" });
        manager.Setup(m => m.LoadedExternalPluginNames).Returns(new List<string> { "ext-b" });
        var (cmd, _, _, _, context) = Arrange(arguments: "list", managerOverride: manager);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("插件列表:");
        output.Should().Contain("wf-a (工作流) — 已加载");
        output.Should().Contain("ext-b (外部) — 已加载");
    }

    [Fact]
    public async Task Execute_ListWithPlugins_SortsNamesDeterministically() {
        var manager = new Mock<IPluginManager>();
        manager.Setup(m => m.LoadedWorkflowPluginNames).Returns(new List<string> { "zeta", "alpha" });
        manager.Setup(m => m.LoadedExternalPluginNames).Returns([]);
        var (cmd, _, _, _, context) = Arrange(arguments: "list", managerOverride: manager);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        var alphaIndex = output.IndexOf("alpha", StringComparison.Ordinal);
        var zetaIndex = output.IndexOf("zeta", StringComparison.Ordinal);
        alphaIndex.Should().BeGreaterThanOrEqualTo(0);
        zetaIndex.Should().BeGreaterThanOrEqualTo(0);
        alphaIndex.Should().BeLessThan(zetaIndex, "插件列表要按名字稳定排序，字典枚举顺序每次启动都不同");
    }

    [Fact]
    public async Task Execute_InstallWithoutPath_ShowsUsage() {
        var (cmd, _, _, _, context) = Arrange(arguments: "install");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /plugin install <exe-path|git地址|owner/repo|URL>");
    }

    [Fact]
    public async Task Execute_InstallWithMissingPath_ShowsPathError() {
        var (cmd, manager, _, _, context) = Arrange(arguments: "install /no/such-tool.exe");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("插件路径不存在: /no/such-tool.exe");
        manager.Verify(m => m.LoadExternalPluginAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_InstallExistingPath_LoadsPluginWithoutConfig() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync("/plugins/tool-x.exe", "bin");
        var (cmd, manager, _, _, context) = Arrange(arguments: "install /plugins/tool-x.exe", fileSystem: fs);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已安装并加载插件: tool-x");
        manager.Verify(m => m.LoadExternalPluginAsync("/plugins/tool-x.exe", "tool-x", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_InstallQuotedPathWithSpaces_StripsQuotesAndLoads() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync("/plugins/my dir/tool-q.exe", "bin");
        var (cmd, manager, _, _, context) = Arrange(
            arguments: "install \"/plugins/my dir/tool-q.exe\"", fileSystem: fs);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已安装并加载插件: tool-q");
        manager.Verify(m => m.LoadExternalPluginAsync("/plugins/my dir/tool-q.exe", "tool-q", It.IsAny<CancellationToken>()), Times.Once,
            "用户为含空格路径加引号时,应按去引号后的真实路径查找与加载");
    }

    [Fact]
    public async Task Execute_InstallExistingPath_AddsToAutoLoadList() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync("/plugins/tool-y.exe", "bin");
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.autoLoadExternalPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        config.Setup(c => c.SetAsync("plugins.autoLoadExternalPlugins", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var (cmd, _, configMock, _, context) = Arrange(
            arguments: "install /plugins/tool-y.exe", configOverride: config, fileSystem: fs);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已安装并加载插件: tool-y");
        output.Should().Contain("已添加到自动加载列表: tool-y");
        configMock.Verify(c => c.SetAsync(
            "plugins.autoLoadExternalPlugins",
            It.Is<string>(json => json.Contains("tool-y")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_InstallAutoLoadPersistFailure_DoesNotClaimAdded() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync("/plugins/tool-z.exe", "bin");
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.autoLoadExternalPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        config.Setup(c => c.SetAsync("plugins.autoLoadExternalPlugins", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var (cmd, _, _, _, context) = Arrange(
            arguments: "install /plugins/tool-z.exe", configOverride: config, fileSystem: fs);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已安装并加载插件: tool-z");
        output.Should().Contain("自动加载列表保存失败");
        output.Should().NotContain("已添加到自动加载列表", "写盘失败不能报已加入自动加载");
    }

    [Fact]
    public async Task Execute_UninstallWithoutName_ShowsUsage() {
        var (cmd, _, _, _, context) = Arrange(arguments: "uninstall");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /plugin uninstall <name>");
    }

    [Fact]
    public async Task Execute_UninstallNotLoaded_ShowsNotLoaded() {
        var (cmd, manager, _, _, context) = Arrange(arguments: "uninstall ghost");
        manager.Setup(m => m.IsPluginLoaded("ghost")).Returns(false);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("插件 'ghost' 未加载");
        output.Should().Contain("使用 /plugin list 查看当前已加载的插件");
        manager.Verify(m => m.UnloadPluginAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_UninstallLoaded_ConfirmsUnload() {
        var (cmd, manager, _, _, context) = Arrange(arguments: "uninstall wf-a");
        manager.Setup(m => m.IsPluginLoaded("wf-a")).Returns(true);
        manager.Setup(m => m.UnloadPluginAsync("wf-a", It.IsAny<PluginUnloadOptions?>()))
            .ReturnsAsync(PluginUnloadResult.Success("wf-a", TimeSpan.Zero));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已卸载插件: wf-a");
    }

    [Fact]
    public async Task Execute_UnloadFailure_ShowsErrorDetail() {
        var (cmd, manager, _, _, context) = Arrange(arguments: "uninstall wf-b");
        manager.Setup(m => m.IsPluginLoaded("wf-b")).Returns(true);
        manager.Setup(m => m.UnloadPluginAsync("wf-b", It.IsAny<PluginUnloadOptions?>()))
            .ReturnsAsync(PluginUnloadResult.Failure("wf-b", TimeSpan.Zero, "alc unload failed"));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("卸载插件失败: wf-b - alc unload failed");
    }

    [Fact]
    public async Task Execute_EnableWithoutName_ShowsUsage() {
        var (cmd, _, _, _, context) = Arrange(arguments: "enable");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /plugin enable <name>");
    }

    private static Mock<IPluginManager> ManagerWithLoaded(params string[] names) {
        var manager = new Mock<IPluginManager>();
        manager.Setup(m => m.LoadedWorkflowPluginNames).Returns([]);
        manager.Setup(m => m.LoadedExternalPluginNames).Returns(names);
        return manager;
    }

    [Fact]
    public async Task Execute_DisableUnknownPlugin_RejectedWithoutPersisting() {
        var config = new Mock<IConfigurationService>();
        var (cmd, _, configMock, _, context) = Arrange(arguments: "disable ghost", configOverride: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("插件 'ghost' 未加载");
        output.Should().Contain("使用 /plugin list 查看当前已加载的插件", "拼错插件名时要给出查看已加载插件的下一步");
        output.Should().NotContain("已禁用插件");
        configMock.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "不存在的插件不能写进 disabledPlugins");
    }

    [Fact]
    public async Task Execute_DisableNewPlugin_PersistsDisabledList() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        config.Setup(c => c.SetAsync("plugins.disabledPlugins", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var (cmd, _, configMock, _, context) = Arrange(arguments: "disable tool-x", configOverride: config, managerOverride: ManagerWithLoaded("tool-x"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已禁用插件: tool-x（重启后生效）");
        configMock.Verify(c => c.SetAsync(
            "plugins.disabledPlugins",
            It.Is<string>(json => json.Contains("tool-x")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_DisableAlreadyDisabled_ShowsIdempotentHint() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync("""["tool-x"]""");
        var (cmd, _, configMock, _, context) = Arrange(arguments: "disable tool-x", configOverride: config, managerOverride: ManagerWithLoaded("tool-x"));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("插件 'tool-x' 已被禁用");
        configMock.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "重复禁用不应重复写配置");
    }

    [Fact]
    public async Task Execute_EnableDisabledPlugin_RemovesFromDisabledList() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync("""["tool-x"]""");
        config.Setup(c => c.SetAsync("plugins.disabledPlugins", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var (cmd, _, configMock, _, context) = Arrange(arguments: "enable tool-x", configOverride: config, managerOverride: ManagerWithLoaded("tool-x"));

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已启用插件: tool-x（重启后生效）");
        configMock.Verify(c => c.SetAsync(
            "plugins.disabledPlugins",
            It.Is<string>(json => !json.Contains("tool-x")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_EnableNotDisabled_ShowsNotDisabledHint() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        var (cmd, _, _, _, context) = Arrange(arguments: "enable tool-x", configOverride: config, managerOverride: ManagerWithLoaded("tool-x"));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("插件 'tool-x' 未被禁用");
    }

    [Fact]
    public async Task Execute_ToggleWithoutConfigService_SilentlyDegrades() {
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
            PluginManager = ManagerWithLoaded("tool-x").Object,
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: "enable tool-x");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new PluginCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().NotContain("已启用插件", "配置服务缺失时(非交互环境)应静默降级不输出状态变更");
    }

    [Fact]
    public async Task Execute_UnknownAction_ShowsSupportedActions() {
        var (cmd, _, _, _, context) = Arrange(arguments: "bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知操作: bogus");
        output.Should().Contain("支持: list, install, enable, disable, uninstall, reload, validate");
    }

    /// <summary>TASK416 — /plugin reload：无外部插件时给出明确说明（不误报成功）。</summary>
    [Fact]
    public async Task Execute_ReloadNoExternalPlugins_ShowsNothingToReload() {
        var (cmd, _, _, _, context) = Arrange(arguments: "reload");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("当前没有已加载的外部插件可重载");
    }

    /// <summary>TASK416 — /plugin reload &lt;name&gt;：未加载给出诱导提示；已加载但非外部（工作流/原生）说明不支持热重载。</summary>
    [Fact]
    public async Task Execute_ReloadUnknownOrNonExternalPlugin_ShowsGuidedMessage() {
        var manager = new Mock<IPluginManager>();
        manager.Setup(m => m.LoadedWorkflowPluginNames).Returns(["wf-a"]);
        manager.Setup(m => m.LoadedExternalPluginNames).Returns([]);
        manager.Setup(m => m.IsPluginLoaded("wf-a")).Returns(true);
        manager.Setup(m => m.GetExternalPlugin("wf-a")).Returns((ExternalPluginHost?)null);
        manager.Setup(m => m.IsPluginLoaded("nope")).Returns(false);
        manager.Setup(m => m.GetExternalPlugin("nope")).Returns((ExternalPluginHost?)null);

        var (cmd, _, _, _, context1) = Arrange(arguments: "reload nope", managerOverride: manager);
        var (_, output1) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context1));
        output1.Should().Contain("插件 'nope' 未加载");

        var (cmd2, _, _, _, context2) = Arrange(arguments: "reload wf-a", managerOverride: manager);
        var (_, output2) = await CommandTestHarness.CaptureOutputAsync(() => cmd2.ExecuteAsync(context2));
        output2.Should().Contain("不是外部插件");
        output2.Should().Contain("不支持热重载");
    }

    /// <summary>TASK416 — /plugins reload（别名 plugins）成功路径：按已加载宿主 ExePath 卸载后重新加载。</summary>
    [Fact]
    public async Task Execute_PluginsAliasReloadExternalPlugin_UnloadsThenReloadsFromExePath() {
        var exe = FilePath.From(System.IO.Path.Combine("plugins", "ext-a.exe"));
        var expectedPath = exe.Value;
        var manager = new Mock<IPluginManager>();
        manager.Setup(m => m.LoadedWorkflowPluginNames).Returns([]);
        manager.Setup(m => m.LoadedExternalPluginNames).Returns(["ext-a"]);
        manager.Setup(m => m.GetExternalPlugin("ext-a")).Returns(new ExternalPluginHost("ext-a", new System.Diagnostics.Process(), exe));
        manager.Setup(m => m.IsPluginLoaded("ext-a")).Returns(true);
        manager.Setup(m => m.UnloadPluginAsync("ext-a", It.IsAny<CancellationToken>()))
            .ReturnsAsync(PluginUnloadResult.Success("ext-a", TimeSpan.Zero));

        var (cmd, _, _, _, context) = Arrange(arguments: "reload", managerOverride: manager);
        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已重载插件: ext-a");
        output.Should().Contain("外部插件重载完成: 1/1");
        manager.Verify(m => m.UnloadPluginAsync("ext-a", It.IsAny<CancellationToken>()), Times.Once);
        manager.Verify(m => m.LoadExternalPluginAsync(expectedPath, "ext-a", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_EnablePersistedDisabledPluginNotLoaded_RemovesFromDisabledList() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync("""["McpInit"]""");
        config.Setup(c => c.SetAsync("plugins.disabledPlugins", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var (cmd, _, configMock, _, context) = Arrange(arguments: "enable mcpinit", configOverride: config);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已启用插件: mcpinit（重启后生效）", "重启后禁用的插件不在已加载集合，也必须能按配置名重新启用");
        configMock.Verify(c => c.SetAsync(
            "plugins.disabledPlugins",
            It.Is<string>(json => !json.Contains("McpInit")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_DisablePersistedDisabledPluginNotLoaded_ShowsAlreadyDisabled() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync("""["McpInit"]""");
        var (cmd, _, configMock, _, context) = Arrange(arguments: "disable McpInit", configOverride: config);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("插件 'McpInit' 已被禁用");
        configMock.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "已禁用但未加载的插件不应重复写入配置");
    }

    [Fact]
    public async Task Execute_ListShowsPersistedDisabledPluginNotLoaded() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync("""["McpInit"]""");
        var (cmd, _, _, _, context) = Arrange(arguments: "list", configOverride: config);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("McpInit (插件) — 已禁用（重启后生效）");
        output.Should().NotContain("当前无已加载的插件");
    }

    [Fact]
    public async Task Execute_ListMarksLoadedPluginAsPendingDisable() {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>()))
            .ReturnsAsync("""["tool-x"]""");
        var (cmd, _, _, _, context) = Arrange(arguments: "list", configOverride: config, managerOverride: ManagerWithLoaded("tool-x"));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("tool-x (外部) — 已加载（已禁用，重启后生效）");
    }


    private static Mock<IGitCommandRunner> GitRunner(bool success = true, string error = "") {
        var runner = new Mock<IGitCommandRunner>();
        runner.Setup(r => r.ExecuteArgvAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = success, ExitCode = success ? 0 : 1, Error = error });
        return runner;
    }

    [Theory]
    [InlineData("owner/repo", "https://github.com/owner/repo", "repo")]
    [InlineData("https://github.com/acme/tool.git", "https://github.com/acme/tool.git", "tool")]
    [InlineData("git@github.com:acme/tool.git", "git@github.com:acme/tool.git", "tool")]
    public async Task Execute_InstallGitSource_SwitchOn_ClonesIntoPluginsDirectory(string target, string expectedCloneTarget, string expectedName) {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "1");
            var git = GitRunner();
            var (cmd, _, _, _, context) = Arrange(arguments: $"install {target}", gitRunner: git.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain($"正在克隆插件仓库: {expectedCloneTarget}");
            output.Should().Contain("未找到 plugin.yaml");
            git.Verify(g => g.ExecuteArgvAsync(
                It.Is<IReadOnlyList<string>>(argv => argv.Count == 5
                    && argv[0] == "clone" && argv[1] == "--depth" && argv[2] == "1"
                    && argv[3] == expectedCloneTarget && argv[4].EndsWith(System.IO.Path.DirectorySeparatorChar + expectedName, StringComparison.Ordinal)),
                It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()), Times.Once, "git 地址 / owner/repo 简写应并发 argv 克隆进 ~/.jcc/plugins/<repo>");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prev);
        }
    }

    [Fact]
    public async Task Execute_InstallGitSource_MasterOff_FallsBackToPathError() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "0");
            var git = GitRunner();
            var (cmd, _, _, _, context) = Arrange(arguments: "install owner/repo", gitRunner: git.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("插件路径不存在: owner/repo");
            git.Verify(g => g.ExecuteArgvAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prev);
        }
    }

    [Fact]
    public async Task Execute_InstallGitSource_CloneSwitchOff_FallsBackToPathError() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        var prevClone = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL_CLONE");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "1");
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL_CLONE", "0");
            var git = GitRunner();
            var (cmd, _, _, _, context) = Arrange(arguments: "install owner/repo", gitRunner: git.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("插件路径不存在: owner/repo");
            git.Verify(g => g.ExecuteArgvAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prevMaster);
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL_CLONE", prevClone);
        }
    }

    [Fact]
    public async Task Execute_InstallGitSource_CloneFails_ShowsCloneError() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "1");
            var git = GitRunner(success: false, error: "repository not found");
            var (cmd, _, _, _, context) = Arrange(arguments: "install owner/repo", gitRunner: git.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("克隆插件仓库失败: repository not found");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prev);
        }
    }

    [Fact]
    public async Task Execute_InstallGitSource_NoGitRunner_ShowsNotRegistered() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "1");
            var (cmd, _, _, _, context) = Arrange(arguments: "install owner/repo");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("Git 命令执行器未注册，无法从 git 安装插件");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prev);
        }
    }

    [Fact]
    public async Task Execute_InstallGitSource_TargetDirectoryExists_RefusesWithoutCloning() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "1");
            var fs = new Mock<IFileSystem>();
            fs.Setup(f => f.DirectoryExists(It.Is<string>(d => d.EndsWith(System.IO.Path.DirectorySeparatorChar + "repo", StringComparison.Ordinal)))).Returns(true);
            var git = GitRunner();
            var (cmd, _, _, _, context) = Arrange(arguments: "install owner/repo", fileSystem: fs.Object, gitRunner: git.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("插件目录已存在:");
            git.Verify(g => g.ExecuteArgvAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prev);
        }
    }

    [Fact]
    public async Task Execute_InstallGitSource_ManifestFound_ReportsReady() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "1");
            var fs = new Mock<IFileSystem>();
            fs.Setup(f => f.FileExists(It.Is<string>(p => p.EndsWith("plugin.yaml", StringComparison.Ordinal)))).Returns(true);
            var (cmd, _, _, _, context) = Arrange(arguments: "install owner/repo", fileSystem: fs.Object, gitRunner: GitRunner().Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("已安装插件: repo");
            output.Should().Contain("检测到 plugin.yaml");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prev);
        }
    }

    [Fact]
    public async Task Execute_InstallGitSource_ManifestSwitchOff_ReportsCloneOnly() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL");
        var prevManifest = Environment.GetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL_MANIFEST");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", "1");
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL_MANIFEST", "0");
            var fs = new Mock<IFileSystem>();
            fs.Setup(f => f.FileExists(It.Is<string>(p => p.EndsWith("plugin.yaml", StringComparison.Ordinal)))).Returns(true);
            var (cmd, _, _, _, context) = Arrange(arguments: "install owner/repo", fileSystem: fs.Object, gitRunner: GitRunner().Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("已安装插件仓库: repo");
            output.Should().NotContain("plugin.yaml");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL", prevMaster);
            Environment.SetEnvironmentVariable("JCC_PLUGIN_GIT_INSTALL_MANIFEST", prevManifest);
        }
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new PluginCommand();
        cmd.Name.Should().Be("plugin");
        cmd.Usage.Should().StartWith("/plugin");
        cmd.Aliases.Should().Contain("plugins");
        cmd.Aliases.Should().Contain("marketplace");
    }
}
