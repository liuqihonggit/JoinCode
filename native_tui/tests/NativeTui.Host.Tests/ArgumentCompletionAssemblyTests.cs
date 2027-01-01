namespace NativeTui.Host.Tests;

/// <summary>
/// TASK407 §7 遗留缺口 — 宿主装配投影测试：/config set &lt;key&gt; 第三 token 值域（布尔/枚举/自由文本）
/// 与 /mcp add 选项名/选项值域；总开关关闭（completion 为 null）时不注入任何候选。
/// </summary>
public sealed class ArgumentCompletionAssemblyTests
{
    private static List<CommandSuggestion> Source() =>
    [
        new("config", "管理配置设置", [], IsHidden: false, Arguments: ["get", "set"]),
        new("mcp", "管理 MCP 服务器", [], IsHidden: false, Arguments: ["list", "add"]),
    ];

    private static T Require<T>(T? value)
        where T : class
    {
        Assert.NotNull(value);
        return value;
    }

    private static ArgumentCompletionValues Completion() => new(
        AdvisorArguments: [],
        McpServers: ["srv-a"],
        PluginNames: [],
        ConfigKeys: [ConfigKeys.DebugLog, ConfigKeys.Theme, ConfigKeys.Model]);

    /// <summary>布尔键：set &lt;key&gt; 第三 token 补 true/false。</summary>
    [Fact]
    public void ConfigSet_BooleanKey_OffersTrueFalse()
    {
        var result = Program.ApplyPickerHints(Source(), null, Completion());
        var config = result.Single(c => c.Name == "config");

        Assert.Equal(["true", "false"], Require(config.NestedArgumentsFor($"set {ConfigKeys.DebugLog}")));
    }

    /// <summary>枚举键：set &lt;key&gt; 第三 token 补注册表静态选项。</summary>
    [Fact]
    public void ConfigSet_EnumKey_OffersStaticOptions()
    {
        var setting = ConfigKeyRegistry.Get(ConfigKeys.Theme);
        Assert.NotNull(setting);
        var expected = setting.Options;
        Assert.NotNull(expected);

        var result = Program.ApplyPickerHints(Source(), null, Completion());
        var config = result.Single(c => c.Name == "config");

        Assert.Equal(expected, Require(config.NestedArgumentsFor($"set {ConfigKeys.Theme}")));
    }

    /// <summary>无静态选项的自由文本键：不产生第三 token 值域（不塞空候选）。</summary>
    [Fact]
    public void ConfigSet_FreeTextKey_HasNoValueDomain()
    {
        var result = Program.ApplyPickerHints(Source(), null, Completion());
        var config = result.Single(c => c.Name == "config");

        Assert.Null(config.NestedArgumentsFor($"set {ConfigKeys.Model}"));
    }

    /// <summary>二级值域仍按快照配置键投影（set 后补配置键）。</summary>
    [Fact]
    public void ConfigSet_SecondToken_OffersConfigKeys()
    {
        var result = Program.ApplyPickerHints(Source(), null, Completion());
        var config = result.Single(c => c.Name == "config");

        Assert.Equal([ConfigKeys.DebugLog, ConfigKeys.Theme, ConfigKeys.Model], Require(config.NestedArgumentsFor("set")));
    }

    /// <summary>/mcp add 选项名候选（短/长形式）与选项值域（传输类型/作用域）。</summary>
    [Fact]
    public void McpAdd_OffersFlagNamesAndFlagValues()
    {
        var result = Program.ApplyPickerHints(Source(), null, Completion());
        var mcp = result.Single(c => c.Name == "mcp");

        Assert.Equal(["-t", "--transport", "-s", "--scope", "-e", "--env"], Require(mcp.FlagArguments));
        Assert.Equal(["stdio", "sse", "http", "websocket"], Require(mcp.FlagValueFor("-t")));
        Assert.Equal(["stdio", "sse", "http", "websocket"], Require(mcp.FlagValueFor("--transport")));
        Assert.Equal(["user", "project"], Require(mcp.FlagValueFor("-s")));
        Assert.Equal(["user", "project"], Require(mcp.FlagValueFor("--scope")));
    }

    /// <summary>总开关关闭（completion 为 null）：不注入二级值域与选项候选，旧行为零变化。</summary>
    [Fact]
    public void CompletionNull_DoesNotInjectNestedOrFlags()
    {
        var result = Program.ApplyPickerHints(Source());
        var mcp = result.Single(c => c.Name == "mcp");
        var config = result.Single(c => c.Name == "config");

        Assert.Null(mcp.FlagArguments);
        Assert.Null(mcp.FlagValueArguments);
        Assert.Null(mcp.NestedArguments);
        Assert.Null(config.NestedArguments);
    }
}
