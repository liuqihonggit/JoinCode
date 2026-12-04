namespace MockServer.E2E.Tests;

/// <summary>
/// 扩展工具 E2E 覆盖测试 — 拆分自 CoverageExpansionTests 以启用 xUnit 集合并行
/// 包含交互工具、结构化输出、Web 工具、步骤完成及 Phase 4 工具类别覆盖测试 (20 个类别)
/// </summary>
[Collection("MockServerShared3")]
public sealed class ExtendedToolCoverageTestsPart2 : CoverageTestBase {
    public ExtendedToolCoverageTestsPart2(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    // ============================================================
    // 交互工具测试
    // ============================================================

    [Fact]
    public async Task ConfirmAction_ShouldConfirm() {
        await RunScriptAsync(ExtendedToolScripts.ConfirmActionTest).ConfigureAwait(true);
    }

    // ============================================================
    // 网络工具测试
    // ============================================================

    [Fact]
    public async Task CompleteStep_ToolCall_ShouldShowStepCompletion() {
        await RunScriptAsync(ExtendedToolScripts.CompleteStepToolTest).ConfigureAwait(true);
    }

    // ============================================================
    // Phase 4: 工具类别覆盖测试 (20 个类别)
    // ============================================================

    [Fact]
    public async Task Snip_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.SnipTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnalyticsReport_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.AnalyticsReportTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task GenerateCsharpCode_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.GenerateCsharpCodeTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task TerminalCapture_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.TerminalCaptureTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task ListPeers_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.ListPeersTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task RemoteTrigger_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.RemoteTriggerTest).ConfigureAwait(true);
    }
}
