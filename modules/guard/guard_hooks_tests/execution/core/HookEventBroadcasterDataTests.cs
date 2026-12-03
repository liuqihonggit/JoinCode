namespace Core.Tests.Hooks;

/// <summary>
/// <see cref="Core.Hooks.HookEventBroadcasterData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class HookEventBroadcasterDataTests {
    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Hooks.HookEventBroadcasterData.Default;
        data.AlwaysEmittedEvents.Should().BeEquivalentTo([HookEvent.SessionStart, HookEvent.Setup]);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Table() {
        var data = Core.Hooks.HookEventBroadcasterData.Parse(
            "always_emitted_events: [\"sessionEnd\"]", "test");
        data.AlwaysEmittedEvents.Should().Equal(HookEvent.SessionEnd);
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        var act = () => Core.Hooks.HookEventBroadcasterData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*always_emitted_events*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Unknown_Event() {
        var act = () => Core.Hooks.HookEventBroadcasterData.Parse(
            "always_emitted_events: [\"notAnEvent\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*HookEvent*");
    }
}
