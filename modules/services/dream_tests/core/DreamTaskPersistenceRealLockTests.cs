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
/// 存储目录必须是**真实可写**路径（<see cref="Path.GetTempPath"/> 下的唯一子目录）：
/// 跨进程租约是 <c>{目标路径}.jcclease</c>，由 <c>CrossProcessLock</c> 用 <c>FileMode.CreateNew</c>
/// 在目标文件同目录原子创建，走的是**物理**文件系统而不是这里的注入 fs。
/// 用 <c>/dream-xxx</c> 这类盘根路径在 Windows 上是能过的（普通用户默认可在盘根建目录），
/// 在 Linux 上 <c>/</c> 只有 root 可写 —— 租约创建失败后 <c>FileWriter</c> 把异常吞成
/// <c>FailureResult</c>，断言只看得到「文件没落盘」，看起来像持久化坏了（CI 上真实踩到）。
/// </para>
/// </summary>
[Collection(RealFileLockCollection.Name)]
[SuppressMessage(
    "FileSystemAbstraction",
    "JCC9001",
    Justification = "跨进程租约必须落真实磁盘（.jcclease 用 CreateNew 与目标同目录），内存 fs 下拿不到真锁；用完删掉唯一临时目录")]
public sealed class DreamTaskPersistenceRealLockTests {
    [Fact]
    public async Task SaveAsync_WithRealFileOperationService_CompletesWithoutSelfDeadlock() {
        var (fs, fileOperations, dir) = CreateTarget();
        try {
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
                Id = "delete-self-deadlock-probe",
                Description = "TASK160",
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
                Id = "two-writes",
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

    private static string TaskFilePath(string dir, string taskId)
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
