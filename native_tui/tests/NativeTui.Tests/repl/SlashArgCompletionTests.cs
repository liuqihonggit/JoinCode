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

    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell(bool completion, bool enterTyped)
    {
        var engine = new FakeReplEngine();
        var banner = new BannerItem("1.0.0", "test-model", "API 按量计费", "/tmp");
        var shell = new ReplShell(engine, banner, new StringWriter(), new ReplShellOptions
        {
            Commands = Commands,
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
}
