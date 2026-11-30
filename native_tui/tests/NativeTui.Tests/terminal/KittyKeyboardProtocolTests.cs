namespace NativeTui.Tests.Terminal;

/// <summary>
/// Kitty 键盘协议启用策略测试（TASK151）— WT 物理 ctrl+shift 快捷键依赖协议消歧义；
/// 非 WT（无 WT_SESSION）不启用，保持旧编码零变化。
/// </summary>
public sealed class KittyKeyboardProtocolTests
{
    [Theory]
    [InlineData("6c8d1f5e-0000-0000-0000-000000000000", true)]
    [InlineData("task151-fake-session", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void ShouldEnable_OnlyWhenWindowsTerminalSession(string? wtSession, bool expected)
    {
        Assert.Equal(expected, KittyKeyboardProtocol.ShouldEnable(wtSession));
    }

    [Fact]
    public void Sequences_PushAndPop()
    {
        Assert.Equal("\u001b[>1u", KittyKeyboardProtocol.EnableDisambiguate);
        Assert.Equal("\u001b[<u", KittyKeyboardProtocol.Disable);
    }
}