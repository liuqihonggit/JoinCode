namespace MockServer.E2E.Tests;

/// <summary>
/// DSG066 工具调用协议 v1 真机路由验证 — 经 MockServer（模拟 LLM）驱动 jcc.exe 执行带控制键的工具调用。
/// </summary>
[Collection("MockServerShared7")]
public sealed class Dsg066ProtocolE2ETests : CoverageTestBase {
    public Dsg066ProtocolE2ETests(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    [Fact]
    public async Task ProtocolControlKeys_StripValid_RejectInvalid() {
        await RunScriptAsync(Dsg066Scripts.ControlKeys_StripValidAndRejectInvalid).ConfigureAwait(true);
    }
}