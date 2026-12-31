namespace Composition.Tests.Commands;

/// <summary>
/// /plugin validate 与 plugins.redirects 重定向测试 — 对齐 Claude Code plugin validate / pluginRedirects：
/// 总开关与子开关提示、按路径或名称校验、输出问题计数；enable/disable 按 plugins.redirects 把旧名映射到受管副本并保留启用状态。
/// </summary>
[Collection("command-output")]
public sealed class PluginCommandManifestTests {
    private static (PluginCommand Command, Mock<IPluginManager> Manager, Mock<IConfigurationService> Config, ChatCommandContext Context) Arrange(
        string arguments = "",
        IFileSystem? fileSystem = null,
        Mock<IPluginManager>? managerOverride = null,
        Mock<IConfigurationService>? configOverride = null) {
        var manager = managerOverride ?? new Mock<IPluginManager>();
        manager.Setup(m => m.LoadedWorkflowPluginNames).Returns([]);
        manager.Setup(m => m.LoadedExternalPluginNames).Returns([]);
        var config = configOverride ?? new Mock<IConfigurationService>();
        var services = new ServiceCollection();
        services.AddSingleton(config.Object);
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fileSystem ?? TestFileSystem.Current,
            ServiceProvider = services.BuildServiceProvider(),
            PluginManager = manager.Object,
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new PluginCommand(), manager, config, context);
    }

    [Fact]
    public async Task Execute_Validate_MasterOff_ShowsDisabledHint() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "0");
            var (cmd, _, _, context) = Arrange(arguments: "validate some-plugin");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("/plugin validate 未开启");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
        }
    }

    [Fact]
    public async Task Execute_Validate_SubSwitchOff_ShowsDisabledHint() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        var prevValidate = Environment.GetEnvironmentVariable("JCC_PLUGIN_VALIDATE");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            Environment.SetEnvironmentVariable("JCC_PLUGIN_VALIDATE", "0");
            var (cmd, _, _, context) = Arrange(arguments: "validate some-plugin");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("/plugin validate 未开启");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
            Environment.SetEnvironmentVariable("JCC_PLUGIN_VALIDATE", prevValidate);
        }
    }

    [Fact]
    public async Task Execute_Validate_WithoutTarget_ShowsUsage() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            var (cmd, _, _, context) = Arrange(arguments: "validate");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("用法: /plugin validate <name|path>");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
        }
    }

    [Fact]
    public async Task Execute_Validate_ValidManifest_ReportsPass() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            var fs = TestFileSystem.Current;
            await fs.WriteAllTextAsync("/plug-ok/plugin.yaml", """
                name: ok-plugin
                node-id: shell
                assembly-path: Ok.dll
                entry-type: Ok.Handlers
                methods:
                  - name: hello
                    entry-method: ExecuteAsync
                """);
            await fs.WriteAllTextAsync("/plug-ok/Ok.dll", "bin");
            var (cmd, _, _, context) = Arrange(arguments: "validate /plug-ok", fileSystem: fs);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("校验插件: /plug-ok");
            output.Should().Contain("校验通过（0 个问题）");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
        }
    }

    [Fact]
    public async Task Execute_Validate_MissingManifest_ReportsProblemCount() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            var (cmd, _, _, context) = Arrange(arguments: "validate /no-such-plugin", fileSystem: TestFileSystem.Current);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("[错误] 未找到 plugin.yaml");
            output.Should().Contain("1 个问题（1 错误 / 0 警告）");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
        }
    }

    [Fact]
    public async Task Execute_Validate_ByName_ResolvesUnderPluginsDirectory() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            var fs = new Mock<IFileSystem>();
            fs.Setup(f => f.FileExists(It.IsAny<string>())).Returns(true);
            fs.Setup(f => f.DirectoryExists(It.IsAny<string>())).Returns(true);
            fs.Setup(f => f.GetDirectories(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SearchOption>())).Returns([]);
            fs.Setup(f => f.ReadAllTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("""
                name: by-name
                node-id: shell
                assembly-path: ByName.dll
                entry-type: ByName.Handlers
                methods:
                  - name: hello
                    entry-method: ExecuteAsync
                """);
            var (cmd, _, _, context) = Arrange(arguments: "validate by-name", fileSystem: fs.Object);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("by-name");
            output.Should().Contain("校验通过（0 个问题）");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
        }
    }

    [Fact]
    public async Task Execute_Validate_OptionalDepsSwitchOff_SkipsOptionalDependencyWarnings() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        var prevOptional = Environment.GetEnvironmentVariable("JCC_PLUGIN_OPTIONAL_DEPS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            Environment.SetEnvironmentVariable("JCC_PLUGIN_OPTIONAL_DEPS", "0");
            var fs = TestFileSystem.Current;
            await fs.WriteAllTextAsync("/plug-opt/plugin.yaml", """
                name: opt-owner
                node-id: shell
                assembly-path: Opt.dll
                entry-type: Opt.Handlers
                methods:
                  - name: hello
                    entry-method: ExecuteAsync
                optional-dependencies:
                  - missing-dep
                """);
            await fs.WriteAllTextAsync("/plug-opt/Opt.dll", "bin");
            var (cmd, _, _, context) = Arrange(arguments: "validate /plug-opt", fileSystem: fs);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("校验通过（0 个问题）");
            output.Should().NotContain("optional-dependencies");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
            Environment.SetEnvironmentVariable("JCC_PLUGIN_OPTIONAL_DEPS", prevOptional);
        }
    }

    [Fact]
    public async Task Execute_Enable_Redirected_EnablesTargetAndKeepsState() {
        var prev = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            var manager = new Mock<IPluginManager>();
            manager.Setup(m => m.LoadedWorkflowPluginNames).Returns([]);
            manager.Setup(m => m.LoadedExternalPluginNames).Returns(new List<string> { "new-plugin" });
            var config = new Mock<IConfigurationService>();
            config.Setup(c => c.GetAsync("plugins.redirects", It.IsAny<CancellationToken>())).ReturnsAsync("""["old-plugin=new-plugin"]""");
            config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>())).ReturnsAsync("""["new-plugin"]""");
            config.Setup(c => c.SetAsync("plugins.disabledPlugins", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var (cmd, _, _, context) = Arrange(arguments: "enable old-plugin", managerOverride: manager, configOverride: config);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("插件 old-plugin 已重定向到 new-plugin（plugins.redirects）");
            output.Should().Contain("已启用插件: new-plugin（重启后生效）");
            config.Verify(c => c.SetAsync(
                "plugins.disabledPlugins",
                It.Is<string>(json => !json.Contains("old-plugin") && !json.Contains("new-plugin")),
                It.IsAny<CancellationToken>()), Times.Once, "重定向后应把受管副本从禁用表移出");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prev);
        }
    }

    [Fact]
    public async Task Execute_Disable_RedirectSwitchOff_DoesNotRedirect() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS");
        var prevRedirects = Environment.GetEnvironmentVariable("JCC_PLUGIN_REDIRECTS");
        try {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", "1");
            Environment.SetEnvironmentVariable("JCC_PLUGIN_REDIRECTS", "0");
            var config = new Mock<IConfigurationService>();
            config.Setup(c => c.GetAsync("plugins.redirects", It.IsAny<CancellationToken>())).ReturnsAsync("""["old-plugin=new-plugin"]""");
            config.Setup(c => c.GetAsync("plugins.disabledPlugins", It.IsAny<CancellationToken>())).ReturnsAsync("[]");
            var (cmd, _, _, context) = Arrange(arguments: "disable old-plugin", configOverride: config);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().NotContain("已重定向");
            output.Should().Contain("插件 'old-plugin' 未加载");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PLUGIN_MANIFEST_TOOLS", prevMaster);
            Environment.SetEnvironmentVariable("JCC_PLUGIN_REDIRECTS", prevRedirects);
        }
    }
}
