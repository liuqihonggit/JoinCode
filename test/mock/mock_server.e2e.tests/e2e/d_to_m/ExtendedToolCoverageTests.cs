namespace MockServer.E2E.Tests;

/// <summary>
/// 扩展工具 E2E 覆盖测试 — 拆分自 CoverageExpansionTests 以启用 xUnit 集合并行
/// 包含交互工具、结构化输出、Web 工具、步骤完成及 Phase 4 工具类别覆盖测试 (20 个类别)
/// </summary>
[Collection("MockServerShared5")]
public sealed class ExtendedToolCoverageTests : CoverageTestBase {
    public ExtendedToolCoverageTests(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    // ============================================================
    // 交互工具测试
    // ============================================================

    [Fact]
    public async Task AskUserQuestion_ShouldAskQuestion() {
        await RunScriptAsync(ExtendedToolScripts.AskUserQuestionTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task WebFetch_ShouldHandleSsrfGuard() {
        await RunScriptAsync(ExtendedToolScripts.WebFetchToolCall).ConfigureAwait(true);
    }

    // ============================================================
    // 进度步骤工具测试
    // ============================================================

    [Fact]
    public async Task ExecuteCsharpCode_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.ExecuteCsharpCodeTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task CtxInspect_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.CtxInspectTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task LspDocumentSymbols_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.LspDocumentSymbolsTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task VcrStatus_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.VcrStatusTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task SubscribePr_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.SubscribePrTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task VoiceStatus_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.VoiceStatusTest).ConfigureAwait(true);
    }
}
