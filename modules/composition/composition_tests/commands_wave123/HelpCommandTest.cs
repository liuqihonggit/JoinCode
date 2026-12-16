namespace Composition.Tests.Commands;

/// <summary>
/// /help 命令单元测试 — 覆盖注册表缺失降级/多分类命令渲染(usage+描述)/
/// 分类分组 Tab 顺序输出/空注册表边界
/// <para>CommandRegistry 为具体类,用真实 ChatCommandRegistry 注册真实命令实例验证渲染链路</para>
/// </summary>
[Collection("command-output")]
public sealed class HelpCommandTest {
    private static ChatCommandContext CreateContext(ChatCommandRegistry? registry, string arguments = "") {
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        return CommandTestHarness.CreateContext(services, arguments: arguments);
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
            () => new HelpCommand().ExecuteAsync(CreateContext(registry, "all")));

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
            () => new HelpCommand().ExecuteAsync(CreateContext(registry, "all")));

        result.ShouldContinue.Should().BeTrue();
        // TabPanel 对多个分类顺序渲染,分类之间应有分隔线
        output.Should().Contain("─", "多分类应渲染 Tab 分隔线");
        var exitIndex = output.IndexOf("/exit", StringComparison.Ordinal);
        var versionIndex = output.IndexOf("/version", StringComparison.Ordinal);
        exitIndex.Should().BeGreaterThanOrEqualTo(0);
        versionIndex.Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task Execute_NoArgs_ShowsCompactFeaturedCommandsAndAllHint() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new PlanCommand());
        registry.Register(new ConfigCommand());
        registry.Register(new VersionCommand());

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(registry)));

        output.Should().Contain("常用命令");
        output.Should().Contain("/exit");
        output.Should().Contain("/plan");
        output.Should().Contain("/config");
        output.Should().Contain("/help all");
        output.Should().NotContain("/version", "默认总览只列高频命令，完整列表走 /help all");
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
    public async Task Execute_WithCommandArgument_ShowsOnlyThatCommand() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new VersionCommand());
        registry.SetCategory("version", ChatCommandCategory.Info);
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "/version");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("命令: /version");
        output.Should().Contain("显示版本信息");
        output.Should().Contain("分类: 信息");
        output.Should().NotContain("/exit", "指定命令时不应回落到整页帮助");
    }

    [Fact]
    public async Task Execute_WithCommandArgument_ShowsStructuredArgumentHelp() {
        var registry = new ChatCommandRegistry();
        registry.Register(new PlanCommand());
        registry.SetCategory("plan", ChatCommandCategory.Agent);
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "plan");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("参数:");
        output.Should().Contain("action");
        output.Should().Contain("计划操作");
        output.Should().Contain("可选值: on, off, status, open");
        output.Should().Contain("description");
        output.Should().Contain("仅 on 时可附带");
        output.Should().Contain("示例:");
        output.Should().Contain("/plan on 重构登录模块");
        output.Should().NotContain("参数: [on|off|status|open]", "结构化参数已展开，不应再重复一行原始参数提示");
    }

    [Fact]
    public async Task Execute_WithConfigCommand_ShowsLifecycleOrderedActions() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ConfigCommand());
        registry.SetCategory("config", ChatCommandCategory.Config);
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "config");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        output.Should().Contain("可选值: list, get, set, remove");
        output.Should().Contain("list=查看当前配置与已知项");
        output.Should().Contain("remove=移除单个键恢复默认");
    }

    [Fact]
    public async Task Execute_WithUnknownCommand_SuggestsClosestWithoutFullList() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new VersionCommand());
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "versio");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未找到命令: versio");
        output.Should().Contain("你是不是要找 /version");
        output.Should().NotContain("/exit", "未命中时不应打印整页列表");
    }

    [Fact]
    public async Task Execute_WithExtraArguments_ShowsUsage() {
        var registry = new ChatCommandRegistry();
        registry.Register(new VersionCommand());
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "version extra");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /help [命令|关键词|all [页码]]");
    }

    /// <summary>不知道英文命令名时按描述关键词搜索 — /help 版本 命中 /version，且不打印整页列表。</summary>
    [Fact]
    public async Task Execute_WithDescriptionKeyword_ListsMatchingCommands() {
        var registry = new ChatCommandRegistry();
        registry.Register(new ExitCommand());
        registry.Register(new VersionCommand());
        var services = CommandTestHarness.CreateServices(commandRegistry: registry);
        var context = CommandTestHarness.CreateContext(services, arguments: "版本");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("按描述匹配到");
        output.Should().Contain("/version");
        output.Should().NotContain("未找到命令");
        output.Should().NotContain("/exit", "未命中的命令不应出现");
    }

    [Fact]
    public async Task Execute_All_SortsCommandsByNameWithinCategoryForStablePaging() {
        static ChatCommandRegistry Build(bool reverse) {
            var registry = new ChatCommandRegistry();
            IChatCommand[] commands = reverse
                ? [new VersionCommand(), new HelpCommand(), new ExitCommand()]
                : [new ExitCommand(), new HelpCommand(), new VersionCommand()];
            foreach (var command in commands) {
                registry.Register(command);
                registry.SetCategory(command.Name, ChatCommandCategory.Info);
            }
            return registry;
        }

        var (_, first) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(Build(false), "all")));
        var (_, second) = await CommandTestHarness.CaptureOutputAsync(
            () => new HelpCommand().ExecuteAsync(CreateContext(Build(true), "all")));

        first.Should().Be(second, "分页内容不能随命令注册顺序漂移，否则跨进程翻页会重复或漏项");
        first.IndexOf("/exit", StringComparison.Ordinal).Should().BeLessThan(first.IndexOf("/help", StringComparison.Ordinal));
        first.IndexOf("/help", StringComparison.Ordinal).Should().BeLessThan(first.IndexOf("/version", StringComparison.Ordinal));
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new HelpCommand();
        cmd.Name.Should().Be("help");
        cmd.Usage.Should().Be("/help [命令|关键词|all [页码]]");
        cmd.Aliases.Should().Contain("?", "? 为 /help 的别名");
        cmd.ExposeToMcp.Should().BeTrue("help 应暴露给 MCP");
    }
}
