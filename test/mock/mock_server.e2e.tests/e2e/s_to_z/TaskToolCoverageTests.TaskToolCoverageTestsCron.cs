namespace MockServer.E2E.Tests;

/// <summary>
/// 任务与调度工具 E2E 覆盖测试 — 拆分自 CoverageExpansionTests 以启用 xUnit 集合并行
/// 包含 TaskCreate/List/Get/Stop/Update/Output 及 CronCreate/Delete/List
/// </summary>
[Collection("MockServerShared5")]
public sealed class TaskToolCoverageTestsCron : CoverageTestBase {
    public TaskToolCoverageTestsCron(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    // ============================================================
    // 任务工具测试
    // ============================================================

    [Fact]
    public async Task CronCreate_ShouldCreateCronJob() {
        await RunScriptAsync(ExtendedToolScripts.CronCreateTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task CronDelete_ShouldDeleteCronJob() {
        await RunScriptAsync(ExtendedToolScripts.CronDeleteTest).ConfigureAwait(true);
    }

    [Fact]
    public async Task CronList_ShouldListScheduledTasks() {
        await RunScriptAsync(SchedulingToolScripts.CronListTest).ConfigureAwait(true);
    }
}
