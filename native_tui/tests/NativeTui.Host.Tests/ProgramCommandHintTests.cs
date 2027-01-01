namespace NativeTui.Host.Tests;

/// <summary>
/// Program 装配层参数提示改写测试（TASK065 F7）— /model 无参被 CommandPickerEngine 拦截走选择器模态，
/// 静态 ArgumentHint "[model-id|default|info]" 诱导用户走带参路径与拦截行为失配 →
/// Host 装配 commands 清单时改写为无参选择器诱导（与拦截声明同点维护；GUI 宿主不拦截不受影响）。
/// </summary>
public sealed class ProgramCommandHintTests
{
    /// <summary>标准命令集（model 带引擎真实 hint 形态 + 对照命令 theme）。</summary>
    private static List<CommandSuggestion> Catalog() =>
    [
        new("model", "切换或查看模型", [], IsHidden: false, ArgumentHint: "[model-id|default|info]"),
        new("theme", "切换控制台主题", [], IsHidden: false, Arguments: ["dark", "light", "auto"]),
    ];

    /// <summary>model 命令 hint 改写为无参选择器提示（消除带参诱导失配）。</summary>
    [Fact]
    public void ApplyPickerHints_RewritesModelHintToPickerIndication()
    {
        var source = Catalog();

        var result = Program.ApplyPickerHints(source);

        Assert.Equal("（无参打开选择器）", result.Single(c => c.Name == "model").ArgumentHint);
    }

    /// <summary>非拦截命令 hint 原样透传（theme 的值域补全不受影响）。</summary>
    [Fact]
    public void ApplyPickerHints_PassesThroughNonInterceptedCommands()
    {
        var result = Program.ApplyPickerHints(Catalog());

        var theme = result.Single(c => c.Name == "theme");
        Assert.Equal(["dark", "light", "auto"], theme.ArgumentValues);
    }

    /// <summary>纯投影不改写源清单（record with 不可变替换 — 装配层无副作用）。</summary>
    [Fact]
    public void ApplyPickerHints_DoesNotMutateSource()
    {
        var source = Catalog();

        _ = Program.ApplyPickerHints(source);

        Assert.Equal("[model-id|default|info]", source.Single(c => c.Name == "model").ArgumentHint);
    }

    /// <summary>TASK214 — 注入实时模型 ID 后 /model 参数模式走真实值清单（ArgumentValues 优先于 ArgumentHint），
    /// 未注入命令的值域不受影响。</summary>
    [Fact]
    public void ApplyPickerHints_InjectsDynamicModelArguments()
    {
        var result = Program.ApplyPickerHints(Catalog(), ["default", "info", "gpt-4o", "claude-sonnet-4"]);

        Assert.Equal(["default", "info", "gpt-4o", "claude-sonnet-4"], result.Single(c => c.Name == "model").ArgumentValues);
        Assert.Equal(["dark", "light", "auto"], result.Single(c => c.Name == "theme").ArgumentValues);
    }

    /// <summary>TASK407 — 动态/二级参数值域注入：/model 动词与 set 后模型名、/advisor 模型名、
    /// /mcp 服务器与 events 子动作、/plugin 插件名、/config 配置键、/effort xhigh 别名。</summary>
    [Fact]
    public void ApplyPickerHints_WithCompletion_InjectsNestedAndDynamicArguments()
    {
        List<CommandSuggestion> source =
        [
            .. Catalog(),
            new("advisor", "配置顾问模型", [], IsHidden: false, Arguments: ["off"]),
            new("mcp", "管理 MCP 服务器", [], IsHidden: false, Arguments: ["list", "remove", "events"]),
            new("plugin", "管理插件", [], IsHidden: false, Arguments: ["list", "enable"]),
            new("config", "管理配置设置", [], IsHidden: false, Arguments: ["get", "set"]),
            new("effort", "调整推理力度", [], IsHidden: false, Arguments: ["low", "medium", "high", "max", "auto", "unset"]),
        ];
        var completion = new ArgumentCompletionValues(
            AdvisorArguments: ["off", "gpt-4o"],
            McpServers: ["srv-a", "srv-b"],
            PluginNames: ["plug-a"],
            ConfigKeys: ["theme", "model"]);

        var result = Program.ApplyPickerHints(source, ["default", "info", "gpt-4o"], completion);

        var model = result.Single(c => c.Name == "model");
        Assert.Equal(["default", "info", "list", "set", "gpt-4o"], model.ArgumentValues);
        Assert.Equal(["gpt-4o"], Nested(model, "set"));
        Assert.Equal(["off", "gpt-4o"], result.Single(c => c.Name == "advisor").ArgumentValues);
        var mcp = result.Single(c => c.Name == "mcp");
        Assert.Equal(["srv-a", "srv-b"], Nested(mcp, "remove"));
        Assert.Equal(["list", "subscribe"], Nested(mcp, "events"));
        Assert.Equal(["srv-a", "srv-b"], Nested(mcp, "events subscribe"));
        Assert.Equal(["plug-a"], Nested(result.Single(c => c.Name == "plugin"), "enable"));
        Assert.Equal(["theme", "model"], Nested(result.Single(c => c.Name == "config"), "get"));
        Assert.Equal(["low", "medium", "high", "max", "xhigh", "auto", "unset"], result.Single(c => c.Name == "effort").ArgumentValues);
    }

    private static string[] Nested(CommandSuggestion command, string key) =>
        command.NestedArgumentsFor(key) ?? [];
}
