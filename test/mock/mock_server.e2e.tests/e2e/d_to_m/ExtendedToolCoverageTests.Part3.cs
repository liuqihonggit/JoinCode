namespace MockServer.E2E.Tests;

/// <summary>
/// 扩展工具 E2E 覆盖测试 — 拆分自 CoverageExpansionTests 以启用 xUnit 集合并行
/// 包含交互工具、结构化输出、Web 工具、步骤完成及 Phase 4 工具类别覆盖测试 (20 个类别)
/// </summary>
[Collection("MockServerShared4")]
public sealed class ExtendedToolCoverageTestsPart3 : CoverageTestBase {
    public ExtendedToolCoverageTestsPart3(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    // ============================================================
    // 交互工具测试
    // ============================================================

    [Fact]
    public async Task WebSearch_ShouldSearchWeb() {
        await RunScriptAsync(WebToolScripts.WebSearchTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task McpListClients_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.McpListClientsTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task Monitor_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.MonitorTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task PolicyList_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.PolicyListTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnalyzeCsharpCode_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.AnalyzeCsharpCodeTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task Repl_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.ReplTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task WebBrowser_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.WebBrowserTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task PermissionListRules_Tool_ShouldWork() {
        await RunScriptAsync(ToolCoverageScripts.PermissionListRulesTest).ConfigureAwait(true);
    }
}
