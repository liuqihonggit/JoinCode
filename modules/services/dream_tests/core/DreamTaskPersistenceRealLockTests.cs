namespace Dream.Tests;

/// <summary>
/// TASK159 — 任务持久化在**真文件锁**下的行为。
/// <para>
/// 为什么需要单独一个测试类：`DreamTaskPersistenceTests` 用的是 <c>InMemoryFileOperationService</c>，
/// 它不做任何加锁，于是「外层 FileLock + 内层 IFileOperationService 自带锁」这种双重加锁
/// 在单测里完全看不出来。真机上它的症状是整合的 LLM 已经返回、写进度文件却卡住，
/// 直到 30 秒超时或取消 —— 表现成「自动整合永远跑不完」。
/// </para>
/// <para>
/// 这里用真 <see cref="FileOperationService"/> + 内存文件系统，靠「必须 5 秒内写完」把自锁钉住。
/// </para>
/// </summary>
[Collection(RealFileLockCollection.Name)]
public sealed class DreamTaskPersistenceRealLockTests {
    [Fact]
    public async Task SaveAsync_WithRealFileOperationService_CompletesWithoutSelfDeadlock() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        var fileOperations = new FileOperationService(fs, new FileOperationConfig());
        var dir = $"/dream-{Guid.NewGuid():N}";
        await using var persistence = new JsonFileDreamTaskPersistence(
            new AutoDreamConfig { AutoMemoryPath = dir }, fileOperations);

        var task = new DreamTaskState {
            Id = "self-deadlock-probe",
            Description = "TASK159",
            StartTime = DateTime.UtcNow,
            SessionsReviewing = 2,
            PriorMtime = 0,
        };

        await persistence.SaveAsync(task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        fs.FileExists(Path.Combine(dir, "tasks", task.Id + ".json")).Should().BeTrue(
            "写成功才算通过 —— 只「没卡住」但没落盘同样是坏的");
    }

    [Fact]
    public async Task SaveAsync_TwiceInARow_DoesNotHoldLockAcrossCalls() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        var fileOperations = new FileOperationService(fs, new FileOperationConfig());
        var dir = $"/dream-{Guid.NewGuid():N}";
        await using var persistence = new JsonFileDreamTaskPersistence(
            new AutoDreamConfig { AutoMemoryPath = dir }, fileOperations);

        var task = new DreamTaskState {
            Id = "two-writes",
            Description = "TASK159",
            StartTime = DateTime.UtcNow,
            SessionsReviewing = 2,
            PriorMtime = 0,
        };

        // 第一次是 RegisterDreamTaskAsync、第二次是 AddDreamTurnAsync —— 真机上正是这两步前后脚。
        await persistence.SaveAsync(task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
        await persistence.SaveAsync(task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        fs.FileExists(Path.Combine(dir, "tasks", task.Id + ".json")).Should().BeTrue();
    }
}
