namespace NativeTui.Tests.Bridge;

/// <summary>
/// 回合失败标记接线测试（子项 B — Composer.FailureHint 闭环）：
/// BridgeEvent.Error / TurnInterrupted 置失败标记；TurnCompleted / TurnStarted（新回合开始）清零；
/// 标记镜像落在 ReplView（driver 持有视图直写，零新增依赖），占位提示消费侧由 FailurePlaceholderTests 覆盖。
/// 形态对齐 BridgeErrorTurnTerminationTests 既有 harness（视图/spinner/banner 直挂）。
/// </summary>
public sealed class FailureTurnFlagTests
{
    private readonly ReplView _view = new();
    private readonly SpinnerItem _spinner = new();
    private readonly BannerItem _banner = new("1.0.0", "test-model", "按量计费", "/tmp");
    private readonly ReplBridgeDriver _driver;

    public FailureTurnFlagTests()
    {
        _driver = new ReplBridgeDriver(_view, _spinner, _banner);
        _view.Messages.Add(_banner);
        _view.Messages.Add(_spinner);
    }

    /// <summary>Error 事件置失败标记（失败后空输入框占位提示消费源）。</summary>
    [Fact]
    public void ErrorEvent_SetsTurnFailed()
    {
        _driver.Apply(new BridgeEvent.TurnStarted());

        _driver.Apply(new BridgeEvent.Error("API 请求失败"));

        Assert.True(_view.TurnFailed);
    }

    /// <summary>回合中断按失败处理：TurnInterrupted 同样置失败标记。</summary>
    [Fact]
    public void TurnInterrupted_SetsTurnFailed()
    {
        _driver.Apply(new BridgeEvent.TurnStarted());

        _driver.Apply(new BridgeEvent.TurnInterrupted());

        Assert.True(_view.TurnFailed);
    }

    /// <summary>正常回合结束（TurnCompleted）清零失败标记，不残留失败占位。</summary>
    [Fact]
    public void TurnCompleted_ClearsTurnFailed()
    {
        _driver.Apply(new BridgeEvent.TurnStarted());
        _driver.Apply(new BridgeEvent.Error("先失败"));
        Assert.True(_view.TurnFailed);

        _driver.Apply(new BridgeEvent.TurnCompleted());

        Assert.False(_view.TurnFailed);
    }

    /// <summary>新回合开始（TurnStarted → BeginTurn）清零失败标记。</summary>
    [Fact]
    public void NewTurnStarted_ClearsTurnFailed()
    {
        _driver.Apply(new BridgeEvent.Error("先失败"));
        Assert.True(_view.TurnFailed);

        _driver.Apply(new BridgeEvent.TurnStarted());

        Assert.False(_view.TurnFailed);
    }
}
