// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace NativeTui.Tests.Repl;

/// <summary>
/// 忙时轮内注入提交测试（TASK415 — 对齐 Kimi Code 2.7/2.11 Follow-up Steer）：
/// ReplShell.FollowUpSteer 开时忙中回车普通文本经 IReplEngine.Steer 注入当前运行回合
///（不排队、不上排队面板、即时回显用户消息）；引擎拒收回落排队；斜杠命令恒排队不 steer。
/// </summary>
public sealed class SteerSubmitTests
{
    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell(bool followUpSteer = true)
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("0.0.0", "m", "b", "C:\\"), new StringWriter());
        shell.FollowUpSteer = followUpSteer;
        shell.SeedContent();
        return (shell, engine);
    }

    private static void Type(ReplShell shell, string text)
    {
        foreach (var ch in text)
            shell.HandleRawKeyPress(new KeyPress(KeyKind.Char, ch.ToString()));
    }

    private static void MakeBusy(ReplShell shell, FakeReplEngine engine)
    {
        engine.Events.Enqueue(new BridgeEvent.TurnStarted());
        shell.DrainEngine();
    }

    /// <summary>开关开 + 引擎受理 — 走 Steer：不 Submit、不进排队面板、用户消息即时回显上屏。</summary>
    [Fact]
    public void BusySubmit_FollowUpSteerOn_TextSteersIntoRunningTurn()
    {
        var (shell, engine) = CreateShell();
        engine.AcceptSteer = true;
        MakeBusy(shell, engine);

        Type(shell, "顺便看看测试");
        shell.Submit();

        Assert.Equal(["顺便看看测试"], engine.Steers);
        Assert.Empty(engine.Submits);
        Assert.Empty(shell.View.QueuedInputs);
        var user = Assert.Single(shell.View.Messages.Items.OfType<UserMessageItem>());
        Assert.Equal("顺便看看测试", user.Text);
        Assert.Equal(string.Empty, shell.Input.Text);
    }

    /// <summary>开关开 + 引擎拒收（无邮箱/无会话）— 回落排队路径（⎿ 已排队 + 不丢消息）。</summary>
    [Fact]
    public void BusySubmit_SteerRejected_FallsBackToQueue()
    {
        var (shell, engine) = CreateShell();
        engine.AcceptSteer = false;
        MakeBusy(shell, engine);

        Type(shell, "拒收回落");
        shell.Submit();

        Assert.Equal(["拒收回落"], engine.Steers);
        Assert.Empty(engine.Submits);
        Assert.Equal(["拒收回落"], shell.View.QueuedInputs);
        Assert.Empty(shell.View.Messages.Items.OfType<UserMessageItem>());
    }

    /// <summary>开关关（默认）— 忙时保持既有排队语义，不调用 Steer。</summary>
    [Fact]
    public void BusySubmit_FollowUpSteerOff_QueuesWithoutSteerCall()
    {
        var (shell, engine) = CreateShell(followUpSteer: false);
        engine.AcceptSteer = true;
        MakeBusy(shell, engine);

        Type(shell, "默认排队");
        shell.Submit();

        Assert.Empty(engine.Steers);
        Assert.Equal(["默认排队"], shell.View.QueuedInputs);
    }

    /// <summary>斜杠命令忙时恒排队 — 命令不是对话输入，不得注入运行回合。</summary>
    [Fact]
    public void BusySubmit_SlashCommand_NeverSteers()
    {
        var (shell, engine) = CreateShell();
        engine.AcceptSteer = true;
        MakeBusy(shell, engine);

        Type(shell, "/compact");
        shell.Submit();

        Assert.Empty(engine.Steers);
        Assert.Equal(["/compact"], shell.View.QueuedInputs);
    }
}
