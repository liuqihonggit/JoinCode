namespace NativeTui.Tests.Terminal;

/// <summary>
/// TASK416 — OSC 11 终端背景色应答负载解析（对齐 Kimi Code 2.11 主题 auto 跟随终端深浅色）：
/// 有效负载按 BT.709 亮度判定浅色/深色；缺通道/非十六进制/空负载返回 null（回退按小时解析）。
/// </summary>
public sealed class TerminalBackgroundTests
{
    [Theory]
    [InlineData("11;rgb:0000/0000/0000", false)]   // 纯黑 → 深色
    [InlineData("11;rgb:ffff/ffff/ffff", true)]    // 纯白 → 浅色
    [InlineData("rgb:ffff/ffff/ffff", true)]       // 无 "11;" 前缀
    [InlineData("11;RGB:FFFF/FFFF/FFFF", true)]    // 大写十六进制
    [InlineData("11;rgb:ffff/0000/0000", false)]   // 纯红亮度 0.2126 < 0.5 → 深色
    [InlineData("11;rgb:0000/ffff/0000", true)]    // 纯绿亮度 0.7152 > 0.5 → 浅色
    [InlineData("11;rgb:ff/ff/ff", true)]          // 2 位十六进制归一化
    [InlineData("11;rgb:8000/8000/8000", true)]    // 中灰恰好略高于 0.5 → 浅色
    public void TryIsLight_ValidPayload_ByLuminance(string payload, bool expected) =>
        Assert.Equal(expected, TerminalBackground.TryIsLight(payload));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("11;")]
    [InlineData("garbage")]
    [InlineData("11;rgb:ffff/ffff")]          // 缺通道
    [InlineData("11;rgb:ffff/ffff/ffff/ffff")] // 多通道
    [InlineData("11;rgb:zzzz/0000/0000")]      // 非十六进制
    [InlineData("11;rgb:12345/0000/0000")]     // 通道位数越界
    public void TryIsLight_InvalidPayload_ReturnsNull(string? payload) =>
        Assert.Null(TerminalBackground.TryIsLight(payload));
}
