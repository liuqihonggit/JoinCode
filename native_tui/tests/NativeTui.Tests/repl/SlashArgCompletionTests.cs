namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK407 斜杠命令参数补全测试 — 别名解析（/color）、多 token 二级值域（/mcp remove）
/// 与 Enter 按原文执行子开关（未方向键选中按输入原文执行，方向键选中后接受选中行）。
/// </summary>
public sealed class SlashArgCompletionTests
{
    private static readonly IReadOnlyList<CommandSuggestion> Commands =
    [
        new("theme", "切换主题", ["color"], IsHidden: false, Arguments: ["dark", "light", "auto"]),
        new("palette", "调色板", [], IsHidden: false, Arguments: ["dark", "light"]),
        new(
            "mcp",
            "管理 MCP 服务器",
            [],
            IsHidden: false,
            Arguments: ["list", "remove", "events"],
            NestedArguments: new Dictionary<string, string[]>
            {
                ["remove"] = ["alpha", "beta"],
                ["events"] = ["list", "subscribe"],
                ["events subscribe"] = ["alpha", "beta"],
            }),
    ];

    private static readonly IReadOnlyList<CommandSuggestion> ConfigCommands =
    [
        new("config", "管理配置设置", [], IsHidden: false, Arguments: ["get", "set"],
            NestedArguments: new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["set"] = ["debuglog", "theme", "model"],
                ["set debuglog"] = ["true", "false"],
                ["set theme"] = ["dark", "light"],
            }),
    ];

    private static readonly IReadOnlyList<CommandSuggestion> McpFlagCommands =
    [
        new("mcp", "管理 MCP 服务器", [], IsHidden: false, Arguments: ["list", "add"],
            FlagArguments: ["-t", "--transport", "-s", "--scope", "-e", "--env", "--web"],
            FlagValueArguments: new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["-t"] = ["stdio", "sse", "http", "websocket"],
                ["--transport"] = ["stdio", "sse", "http", "websocket"],
                ["-s"] = ["user", "project"],
                ["--scope"] = ["user", "project"],
            }),
    ];

    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell(bool completion, bool enterTyped) =>
        CreateShell(Commands, completion, enterTyped);

    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell(IReadOnlyList<CommandSuggestion> commands, bool completion, bool enterTyped)
    {
        var engine = new FakeReplEngine();
        var banner = new BannerItem("1.0.0", "test-model", "API 按量计费", "/tmp");
        var shell = new ReplShell(engine, banner, new StringWriter(), new ReplShellOptions
        {
            Commands = commands,
            SlashArgumentCompletion = completion,
            SlashArgumentEnterTyped = enterTyped,
        });
        shell.SeedContent();
        return (shell, engine);
    }

    private static void Type(ReplShell shell, string text)
    {
        foreach (var c in text)
        {
            shell.HandleKey(new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));
        }
    }

    private static void Press(ReplShell shell, ConsoleKey key) =>
        shell.HandleKey(new ConsoleKeyInfo('\0', key, false, false, false));

    /// <summary>总开关关闭：别名不补全（旧行为零变化）。</summary>
    [Fact]
    public void AliasArgument_CompletionOff_NoSuggestions()
    {
        var (shell, _) = CreateShell(completion: false, enterTyped: true);
        Type(shell, "/color d");
        Assert.False(shell.Suggester?.IsActive);
    }

    /// <summary>TASK407 总开关开启：/color（theme 别名）参数前缀可过滤并 Tab 补全且保留别名。</summary>
    [Fact]
    public void AliasArgument_CompletionOn_TabCompletesAndKeepsAlias()
    {
        var (shell, _) = CreateShell(completion: true, enterTyped: true);
        Type(shell, "/color d");
        Assert.NotNull(shell.Suggester);
        Assert.True(shell.Suggester.IsArgumentMode);
        Assert.Equal(["dark"], shell.Suggester.Items.Select(i => i.Name).ToArray());
        Press(shell, ConsoleKey.Tab);
        Assert.Equal("/color dark ", shell.Input.Text);
    }

    /// <summary>总开关关闭：第二 token 不触发建议（旧行为）。</summary>
    [Fact]
    public void NestedArgument_CompletionOff_NoSuggestions()
    {
        var (shell, _) = CreateShell(completion: false, enterTyped: true);
        Type(shell, "/mcp remove al");
        Assert.False(shell.Suggester?.IsActive);
    }

    /// <summary>总开关开启：第二 token 按 NestedArguments 过滤，Tab 补全保留前置 token。</summary>
    [Fact]
    public void NestedArgument_CompletionOn_TabCompletesSecondToken()
    {
        var (shell, _) = CreateShell(completion: true, enterTyped: true);
        Type(shell, "/mcp remove al");
        Assert.NotNull(shell.Suggester);
        Assert.True(shell.Suggester.IsArgumentMode);
        Assert.True(shell.Suggester.HasRealArgumentValues);
        Assert.Equal(["alpha"], shell.Suggester.Items.Select(i => i.Name).ToArray());
        Press(shell, ConsoleKey.Tab);
        Assert.Equal("/mcp remove alpha ", shell.Input.Text);
    }

    /// <summary>总开关开启：多 token 路径（events subscribe → 服务器名）可取更深层值域。</summary>
    [Fact]
    public void NestedArgument_DeepTokens_TabCompletesServerAfterSubscribe()
    {
        var (shell, _) = CreateShell(completion: true, enterTyped: true);
        Type(shell, "/mcp events subscribe b");
        Assert.NotNull(shell.Suggester);
        Assert.Equal(["beta"], shell.Suggester.Items.Select(i => i.Name).ToArray());
        Press(shell, ConsoleKey.Tab);
        Assert.Equal("/mcp events subscribe beta ", shell.Input.Text);
    }

    /// <summary>子开关开启：参数建议激活时未方向键选中，Enter 按输入原文提交（不自动改成建议值）。</summary>
    [Fact]
    public void EnterTyped_On_NoArrow_SubmitsRawInput()
    {
        var (shell, engine) = CreateShell(completion: true, enterTyped: true);
        Type(shell, "/palette d");
        Press(shell, ConsoleKey.Enter);
        Assert.Equal(["/palette d"], engine.Submits);
    }

    /// <summary>子开关开启：方向键选中某行后 Enter 接受该行并提交。</summary>
    [Fact]
    public void EnterTyped_On_AfterArrow_AcceptsSelectedRow()
    {
        var (shell, engine) = CreateShell(completion: true, enterTyped: true);
        Type(shell, "/palette d");
        Press(shell, ConsoleKey.DownArrow);
        Press(shell, ConsoleKey.Enter);
        Assert.Equal(["/palette dark"], engine.Submits);
    }

    /// <summary>子开关关闭（总开关开启）：恢复旧行为 — Enter 直接接受选中建议并提交。</summary>
    [Fact]
    public void EnterTyped_Off_AcceptsSelectedRowWithoutArrow()
    {
        var (shell, engine) = CreateShell(completion: true, enterTyped: false);
        Type(shell, "/palette d");
        Press(shell, ConsoleKey.Enter);
        Assert.Equal(["/palette dark"], engine.Submits);
    }

    /// <summary>总开关开启：/config set &lt;布尔键&gt; 第三 token 补 true/false。</summary>
    [Fact]
    public void ConfigSet_BooleanKey_CompletionOn_OffersTrueFalse()
    {
        var (shell, _) = CreateShell(ConfigCommands, completion: true, enterTyped: true);
        Type(shell, "/config set debuglog ");
        Assert.NotNull(shell.Suggester);
        Assert.True(shell.Suggester.IsArgumentMode);
        Assert.True(shell.Suggester.HasRealArgumentValues);
        Assert.Equal(["true", "false"], shell.Suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>总开关开启：/config set &lt;枚举键&gt; 第三 token 补静态选项。</summary>
    [Fact]
    public void ConfigSet_EnumKey_CompletionOn_OffersOptions()
    {
        var (shell, _) = CreateShell(ConfigCommands, completion: true, enterTyped: true);
        Type(shell, "/config set theme d");
        Assert.NotNull(shell.Suggester);
        Assert.Equal(["dark"], shell.Suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>总开关开启：无值域的自由文本键不产生空候选。</summary>
    [Fact]
    public void ConfigSet_FreeTextKey_CompletionOn_NoCandidates()
    {
        var (shell, _) = CreateShell(ConfigCommands, completion: true, enterTyped: true);
        Type(shell, "/config set model x");
        Assert.False(shell.Suggester?.IsActive);
    }

    /// <summary>总开关关闭：第三 token 不触发建议（旧行为零变化）。</summary>
    [Fact]
    public void ConfigSet_CompletionOff_NoSuggestions()
    {
        var (shell, _) = CreateShell(ConfigCommands, completion: false, enterTyped: true);
        Type(shell, "/config set debuglog ");
        Assert.False(shell.Suggester?.IsActive);
    }

    /// <summary>NestedArguments 键查找大小写不敏感：/config SET DEBUGLOG 仍命中布尔值域。</summary>
    [Fact]
    public void ConfigSet_NestedLookup_IsCaseInsensitive()
    {
        var (shell, _) = CreateShell(ConfigCommands, completion: true, enterTyped: true);
        Type(shell, "/config SET DEBUGLOG t");
        Assert.NotNull(shell.Suggester);
        Assert.Equal(["true"], shell.Suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>总开关开启：/mcp add &lt;name&gt; 后以 - 开头的 token 补选项名清单。</summary>
    [Fact]
    public void McpAdd_FlagPrefix_CompletionOn_OffersFlagNames()
    {
        var (shell, _) = CreateShell(McpFlagCommands, completion: true, enterTyped: true);
        Type(shell, "/mcp add srv -");
        Assert.NotNull(shell.Suggester);
        Assert.True(shell.Suggester.IsArgumentMode);
        Assert.Equal(["-t", "--transport", "-s", "--scope", "-e", "--env", "--web"],
            shell.Suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>总开关开启：-t/--transport 后补传输类型候选。</summary>
    [Fact]
    public void McpAdd_TransportFlag_CompletionOn_OffersTransports()
    {
        var (shell, _) = CreateShell(McpFlagCommands, completion: true, enterTyped: true);
        Type(shell, "/mcp add srv -t s");
        Assert.NotNull(shell.Suggester);
        Assert.Equal(["stdio", "sse"], shell.Suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>总开关开启：-s/--scope 后补作用域候选。</summary>
    [Fact]
    public void McpAdd_ScopeFlag_CompletionOn_OffersScopes()
    {
        var (shell, _) = CreateShell(McpFlagCommands, completion: true, enterTyped: true);
        Type(shell, "/mcp add srv -s u");
        Assert.NotNull(shell.Suggester);
        Assert.Equal(["user"], shell.Suggester.Items.Select(i => i.Name).ToArray());
    }

    /// <summary>总开关关闭：选项 token 不触发建议（旧行为零变化）。</summary>
    [Fact]
    public void McpAdd_Flag_CompletionOff_NoSuggestions()
    {
        var (shell, _) = CreateShell(McpFlagCommands, completion: false, enterTyped: true);
        Type(shell, "/mcp add srv -");
        Assert.False(shell.Suggester?.IsActive);
    }
}
