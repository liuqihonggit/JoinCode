namespace MockServer.E2E.Tests;

/// <summary>
/// 托管工具任务可见性（ADR 0173 P5d）— 真机验证"模型在 list 里看得见自己派出去的后台任务"。
/// <para>锁三件事：托管任务出现在 <c>shell_background_list</c> 的独立小节；行里带可查询句柄；
/// 按组计数是 <c>托管数/调用数</c> 且这次 backend 调用被计进所在组。</para>
/// </summary>
[Collection("MockServerShared7")]
public sealed class ToolTaskVisibilityE2ETests : CoverageTestBase {
    public ToolTaskVisibilityE2ETests(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    /// <summary>
    /// 一次用户输入内：先托管一个 backend 工具，再列举后台任务 —— 两者必须互不遮蔽。
    /// 少了这条，主代理会把"已经托管在跑"当成"什么都没跑"，从而重复发起同一个长跑调用。
    /// </summary>
    [Fact]
    public async Task ManagedTask_IsVisibleInUnifiedList() {
        await RunScriptAsync(ToolTaskScripts.ManagedTaskVisibleInUnifiedList).ConfigureAwait(true);
    }
}
