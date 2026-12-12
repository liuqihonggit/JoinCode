namespace Composition.Tests.Commands;

/// <summary>
/// /help 命令单元测试 — 覆盖注册表缺失降级/多分类命令渲染(usage+描述)/
/// 分类分组 Tab 顺序输出/空注册表边界
/// <para>CommandRegistry 为具体类,用真实 ChatCommandRegistry 注册真实命令实例验证渲染链路</para>
/// </summary>
[Collection("command-output")]
public sealed class HelpCommandTest {
    private static ChatCommandContext CreateContext(ChatCommandRegistry? registry) {
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        return CommandTestHarness.CreateContext(services);
    }

    [Fact]
    public async Task Execute_WithoutRegistry_ShowsUnavailableMessage() {
        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(registry: null)));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("命令注册表不可用。", "注册表缺失应提示而非抛异常");
    }

    [Fact]
    public async Task Execute_WithEmptyRegistry_RendersWithoutCommands() {
        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(new ChatCommandRegistry())));

        result.ShouldContinue.Should().BeTrue();
        output.Should().NotContain("/exit", "空注册表不应渲染任何命令");
    }

    [Fact]
    public async Task Execute_WithRegisteredCommands_RendersUsageAndDescription() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new VersionCommand());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(registry)));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("/exit", "应渲染命令 usage");
        output.Should().Contain("退出程序", "应渲染命令描述");
        output.Should().Contain("/version");
        output.Should().Contain("显示版本信息");
    }

    [Fact]
    public async Task Execute_GroupsCommandsByCategoryWithSeparators() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new VersionCommand());
        // 分类由源码生成器在生产路径自动设置,测试手动补齐模拟真实注册形态
        registry.SetCategory("exit", ChatCommandCategory.Session);
        registry.SetCategory("version", ChatCommandCategory.Info);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(registry)));

        result.ShouldContinue.Should().BeTrue();
        // TabPanel 对多个分类顺序渲染,分类之间应有分隔线
        output.Should().Contain("─", "多分类应渲染 Tab 分隔线");
        var exitIndex = output.IndexOf("/exit", StringComparison.Ordinal);
        var versionIndex = output.IndexOf("/version", StringComparison.Ordinal);
        exitIndex.Should().BeGreaterThanOrEqualTo(0);
        versionIndex.Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task Execute_HiddenCommand_ShouldNotBeListed() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new BuddyCommand());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(registry)));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("/exit");
        output.Should().NotContain("/buddy", "IsHidden 命令不应出现在帮助列表");
    }

    [Fact]
    public async Task Execute_WithCommandArgument_ShowsThatCommandDetail() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new VersionCommand());
        registry.SetCategory("exit", ChatCommandCategory.Session);
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "exit");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("/exit", "应命中 /exit 详情");
        output.Should().Contain("用法:", "详情应给用法");
        output.Should().Contain("分类: 会话", "详情应给分类");
        output.Should().Contain("别名: /x", "详情应给别名（此前 /exit 的别名在 /help 里完全不可见）");
        output.Should().NotContain("/version", "带参数时不再渲染全量列表");
    }

    [Fact]
    public async Task Execute_WithAliasArgument_ResolvesToCanonicalCommand() {
        var registry = new ChatCommandRegistry();
        registry.Register(new HelpCommand());
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "/?");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("/help", "别名（含前导 /）应解析到规范命令名");
    }

    [Fact]
    public async Task Execute_WithUnknownArgument_GivesSuggestionInsteadOfFullList() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new VersionCommand());
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "exi");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未找到命令: /exi");
        output.Should().Contain("/exit", "拼写近邻应给出最接近的命令");
        output.Should().Contain("输入 /help 查看全部命令", "未知主题要给总入口");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new HelpCommand();
        cmd.Name.Should().Be("help");
        cmd.Usage.Should().Be("/help [命令]", "带参数形态要写进用法，否则没人知道能查单条命令");
        cmd.Aliases.Should().Contain("?", "? 为 /help 的别名");
        cmd.ExposeToMcp.Should().BeTrue("help 应暴露给 MCP");
    }
}
