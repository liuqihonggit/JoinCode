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
/// 这里用真 <see cref="FileOperationService"/> + 内存文件系统承载内容，靠「必须 5 秒内写完」把自锁钉住。
/// </para>
/// <para>
/// 租约锚点跟随内容所在的文件系统（<see cref="IFileSystem.IsProcessShared"/>）：内存文件系统不跨进程共享，
/// 只做进程内占位，因此这条用例检查的正是「同一条 async 链自己等自己」——外层持锁再让内层抢同一 key
/// 会被 <c>InProcessLeaseRegistry</c> 立即拒绝，而不是等满超时。
/// </para>
/// <para>
/// 路径仍取 <see cref="Path.GetTempPath"/> 下的真实可写目录：真机/物理文件系统下租约文件是
/// <c>{目标路径}.jcclease</c>，需要目标目录真实存在；无论租约走物理还是进程内，这条用例都成立。
/// </para>
/// </summary>
[Collection(RealFileLockCollection.Name)]
[SuppressMessage(
    "FileSystemAbstraction",
    "JCC9001",
    Justification = "用真实可写临时目录作为路径锚点（物理文件系统下 .jcclease 需与目标同目录）；内容写入注入的内存 fs，用完删掉该目录")]
public sealed class DreamTaskPersistenceRealLockTests {
    [Fact]
    public async Task SaveAsync_WithRealFileOperationService_CompletesWithoutSelfDeadlock() {
        var (fs, fileOperations, dir) = CreateTarget();
        try {
            await using var persistence = new JsonFileDreamTaskPersistence(
                new AutoDreamConfig { AutoMemoryPath = dir }, fileOperations);

            var task = new DreamTaskState {
                Id = TaskId.From("self-deadlock-probe"),
                Description = "TASK159",
                StartTime = DateTime.UtcNow,
                SessionsReviewing = 2,
                PriorMtime = 0,
            };

            await persistence.SaveAsync(task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

            fs.FileExists(TaskFilePath(dir, task.Id)).Should().BeTrue(
                "写成功才算通过 —— 只「没卡住」但没落盘同样是坏的");
        } finally {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task DeleteAsync_WithRealFileOperationService_CompletesWithoutSelfDeadlock() {
        var (fs, fileOperations, dir) = CreateTarget();
        try {
            await using var persistence = new JsonFileDreamTaskPersistence(
                new AutoDreamConfig { AutoMemoryPath = dir }, fileOperations);

            var task = new DreamTaskState {
                Id = TaskId.From("delete-self-deadlock-probe"),
                Description = "TASK259",
                StartTime = DateTime.UtcNow,
                SessionsReviewing = 2,
                PriorMtime = 0,
            };

            await persistence.SaveAsync(task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            fs.FileExists(TaskFilePath(dir, task.Id)).Should().BeTrue("前置条件：文件必须已落盘");

            // 旧实现 DeleteAsync 自己先 FileLock.AcquireAsync，再调 IFileOperationService.DeleteFileAsync，
            // 后者（FileWriter.DeleteFileWithLockAsync）又对同一路径加锁 —— 同一 async 流自锁，
            // 测试环境要等满 5s 租约超时，异常还被 FileWriter 吞成 false。真机是 30s 卡死。
            await persistence.DeleteAsync(task.Id).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(true);

            fs.FileExists(TaskFilePath(dir, task.Id)).Should().BeFalse("删除必须真的发生，不能只是「没抛异常」");
        } finally {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task SaveAsync_TwiceInARow_DoesNotHoldLockAcrossCalls() {
        var (fs, fileOperations, dir) = CreateTarget();
        try {
            await using var persistence = new JsonFileDreamTaskPersistence(
                new AutoDreamConfig { AutoMemoryPath = dir }, fileOperations);

            var task = new DreamTaskState {
                Id = TaskId.From("two-writes"),
                Description = "TASK159",
                StartTime = DateTime.UtcNow,
                SessionsReviewing = 2,
                PriorMtime = 0,
            };

            // 第一次是 RegisterDreamTaskAsync、第二次是 AddDreamTurnAsync —— 真机上正是这两步前后脚。
            await persistence.SaveAsync(task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            await persistence.SaveAsync(task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

            fs.FileExists(TaskFilePath(dir, task.Id)).Should().BeTrue();
        } finally {
            Cleanup(dir);
        }
    }

    private static (Testing.Common.Services.InMemoryFileSystem Fs, FileOperationService FileOperations, string Dir) CreateTarget() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        var fileOperations = new FileOperationService(fs, new FileOperationConfig());
        var dir = Path.Combine(Path.GetTempPath(), "jcc-dream-lock-" + Guid.NewGuid().ToString("N"));
        return (fs, fileOperations, dir);
    }

    private static string TaskFilePath(string dir, TaskId taskId)
        => Path.Combine(dir, "tasks", taskId + ".json");

    /// <summary>删除本次创建的唯一临时目录（租约文件与目录都在里面，留着会污染下一轮）。</summary>
    private static void Cleanup(string dir) {
        try {
            if (Directory.Exists(dir)) {
                Directory.Delete(dir, recursive: true);
            }
        } catch (IOException ex) {
            // 租约心跳/句柄释放有毫秒级延迟时删不掉 —— 临时目录，留给系统清理即可，不影响结论。
            Console.WriteLine($"[TASK159] 临时目录清理失败（不影响结论）: {ex.Message}");
        }
    }
}
