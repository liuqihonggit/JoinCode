namespace Composition.Tests.Commands;

/// <summary>
/// /config list「已知配置项」分组折叠密度专项测试 — ConfigListFold 开关关/开二态、展开入口与非法参数拦截。
/// <para>开关目录条目（flags.yaml / JccFeatureFlag / JccFeatureFlags 门面）由主代理合并后本批用例方可执行；
/// 未合并前 <c>FeatureFlagCatalog.GetBool</c> 会因未登记枚举抛 <see cref="ArgumentOutOfRangeException"/>，属预期。</para>
/// </summary>
[Collection("command-output")]
public sealed class ConfigListFoldCommandTests {
    private const string FoldFlag = "JCC_CONFIG_LIST_FOLD";

    private const string HintFlag = "JCC_CONFIG_LIST_FOLD_HINT";

    private static (ConfigCommand Command, Mock<IConfigurationService> Config, ChatCommandContext Context) Arrange(
        string arguments = "",
        Dictionary<string, string>? allConfig = null) {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(allConfig ?? []);
        config.Setup(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var services = CommandTestHarness.CreateServices(configureDi: di => di.AddSingleton(config.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new ConfigCommand(), config, context);
    }

    private static string? SaveFoldEnv() => Environment.GetEnvironmentVariable(FoldFlag);

    private static void RestoreFoldEnv(string? previous) => Environment.SetEnvironmentVariable(FoldFlag, previous);

    [Fact]
    public async Task Execute_List_FoldOff_KeepsFlatKnownSettings() {
        var previous = SaveFoldEnv();
        Environment.SetEnvironmentVariable(FoldFlag, "false");
        try {
            var (cmd, _, context) = Arrange(arguments: "list");

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            // 旧平铺逐行保留：未设置键的描述与可选值都在清单里
            output.Should().Contain("按键绑定模式");
            output.Should().Contain("[default/vim]");
            // 折叠视图的分组组头（前缀 .*）不得出现在关闭态
            output.Should().NotContain("sandbox.*");
            output.Should().NotContain("statusline.*");
        } finally {
            RestoreFoldEnv(previous);
        }
    }

    [Fact]
    public async Task Execute_List_FoldOn_GroupsAndHidesUnsetKeys() {
        var previous = SaveFoldEnv();
        Environment.SetEnvironmentVariable(FoldFlag, "true");
        try {
            var (cmd, _, context) = Arrange(
                arguments: "list",
                allConfig: new Dictionary<string, string> {
                    ["theme"] = "dark",
                    ["language"] = "zh",
                });

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            // 分组组头：通用组排最前，带点前缀组以 .* 展示
            output.Should().Contain("通用");
            output.Should().Contain("sandbox.*");
            output.Should().Contain("permissions.*");
            output.Should().Contain("statusline.*");
            // 组头汇总项数与已设置数
            output.Should().Contain("项");
            output.Should().Contain("已设置");
            // 展开入口提示可见
            output.Should().Contain("查看完整清单: /config list all");
            // 已设置键保留在折叠视图内
            output.Should().Contain("theme");
            output.Should().Contain("language");
            // 未设置键不逐条刷屏：编辑器模式/输出风格及其键名均不出现
            output.Should().NotContain("editorMode");
            output.Should().NotContain("按键绑定模式");
            output.Should().NotContain("outputStyle");
        } finally {
            RestoreFoldEnv(previous);
        }
    }

    [Fact]
    public async Task Execute_List_FoldOn_HintChildOff_HidesHintLineButKeepsGroups() {
        var previousFold = SaveFoldEnv();
        var previousHint = Environment.GetEnvironmentVariable(HintFlag);
        Environment.SetEnvironmentVariable(FoldFlag, "true");
        Environment.SetEnvironmentVariable(HintFlag, "false");
        try {
            var (cmd, _, context) = Arrange(arguments: "list");

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            // 分组折叠视图仍按前缀分组展示
            output.Should().Contain("通用");
            output.Should().Contain("sandbox.*");
            // 提示子开关关：分组视图不输出「查看完整清单」提示行
            output.Should().NotContain("查看完整清单: /config list all");
        } finally {
            Environment.SetEnvironmentVariable(FoldFlag, previousFold);
            Environment.SetEnvironmentVariable(HintFlag, previousHint);
        }
    }

    [Fact]
    public async Task Execute_List_FoldOn_ListAll_ShowsFullFlatList() {
        var previous = SaveFoldEnv();
        Environment.SetEnvironmentVariable(FoldFlag, "true");
        try {
            var (cmd, _, context) = Arrange(arguments: "list all");

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            // 展开入口回到旧平铺：未设置键的描述与可选值完整可见
            output.Should().Contain("按键绑定模式");
            output.Should().Contain("concise/normal/verbose");
            output.Should().NotContain("sandbox.*");
        } finally {
            RestoreFoldEnv(previous);
        }
    }

    [Fact]
    public async Task Execute_List_FoldOn_ExpandAlias_ShowsFullFlatList() {
        var previous = SaveFoldEnv();
        Environment.SetEnvironmentVariable(FoldFlag, "true");
        try {
            var (cmd, _, context) = Arrange(arguments: "list expand");

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            output.Should().Contain("按键绑定模式");
            output.Should().Contain("concise/normal/verbose");
            output.Should().NotContain("permissions.*");
        } finally {
            RestoreFoldEnv(previous);
        }
    }

    [Fact]
    public async Task Execute_List_UnknownSecondArg_StillRejected_WhenFoldOn() {
        var previous = SaveFoldEnv();
        Environment.SetEnvironmentVariable(FoldFlag, "true");
        try {
            var (cmd, config, context) = Arrange(arguments: "list bogus");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("未知参数: bogus");
            output.Should().Contain("用法: /config list");
            config.Verify(c => c.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never,
                "非法第二参数不得读取配置");
        } finally {
            RestoreFoldEnv(previous);
        }
    }
}
