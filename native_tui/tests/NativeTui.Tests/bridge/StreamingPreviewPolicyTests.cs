namespace NativeTui.Tests.Bridge;

/// <summary>TASK069 #13 流式预览门控策略 — 基准 REPL.tsx:1495 的 yank 保护，
/// 但 WT_SESSION 经真机验证无 cursor-up 视口 yank（2026-11-29 可见区采样），故放行：
/// shouldStream = !reducedMotion && !(isWindows && WT_SESSION 缺失)。注入式纯函数（不读真实环境，可测）。</summary>
public sealed class StreamingPreviewPolicyTests
{
    [Theory]
    [InlineData(false, false, null, true)]   // 非 Windows 无 WT_SESSION → 流式
    [InlineData(true, false, null, false)]   // reducedMotion → 禁
    [InlineData(false, true, null, false)]   // Windows conhost → 禁（cursor-up yank bug）
    [InlineData(false, false, "abc", true)]  // WT_SESSION（WSL in Windows Terminal）→ 放行
    [InlineData(false, true, "abc", true)]   // Windows Terminal → 放行（真机无 yank）
    [InlineData(false, false, "", true)]     // WT_SESSION 空串 → 视为未设置
    [InlineData(true, true, "abc", false)]   // reducedMotion 优先 → 全禁
    public void ShouldAllowStreaming_MatchesPolicyContract(bool reducedMotion, bool isWindows, string? wtSession, bool expected) =>
        Assert.Equal(expected, StreamingPreviewPolicy.ShouldAllowStreaming(reducedMotion, isWindows, wtSession));
}
