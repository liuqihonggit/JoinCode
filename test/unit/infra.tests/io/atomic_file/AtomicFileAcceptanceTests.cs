namespace Infra.IO.Tests;

/// <summary>
/// 原子文件操作验收 — 锁定「写者原子替换、读者永不见半截」这条契约。
/// <para>
/// 重构前同一套「取租约 → 临时文件 → rename」在 FileWriter / FileEditor /
/// ThrottledFileService 里各写一份；本组测试只依赖 <see cref="AtomicFile"/>，
/// 任何一处实现退化（例如去掉 rename 直接覆盖、或读路径重新加锁阻塞替换）都会在这里变红。
/// </para>
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class AtomicFileAcceptanceTests {
    private const int PayloadSize = 4096;

    private static string NewPayload(int index) {
        var body = new string((char)('a' + (index % 26)), PayloadSize);
        return $"BEGIN:{index}:{body}:END:{index}";
    }

    private static string CreateSandboxDir() {
        var dir = Path.Combine(Path.GetTempPath(), "jcc-atomic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void AssertComplete(string text) {
        text.Should().MatchRegex(@"^BEGIN:\d+:[a-z]+:END:\d+$", "只允许完整的旧版或新版，不得是半截内容");
    }

    [Fact]
    public async Task ParallelWrites_LeaveExactlyOneCompletePayload() {
        var dir = CreateSandboxDir();
        var path = Path.Combine(dir, "shared.txt");
        await using var fs = new PhysicalFileSystem();
        var config = new FileOperationConfig();
        var payloads = Enumerable.Range(0, 8).Select(NewPayload).ToArray();

        try {
            var results = await Task.WhenAll(payloads.Select(payload => Task.Run(async () => {
                var writer = new FileWriter(fs, config);
                FileWriteResult? last = null;
                for (var round = 0; round < 3; round++) {
                    last = await writer.WriteFileAsync(path, payload, CancellationToken.None).ConfigureAwait(true);
                }
                return last ?? throw new InvalidOperationException("写循环未执行");
            }))).ConfigureAwait(true);

            results.Should().OnlyContain(r => r.Success, "并发写不得有失败或超时");
            var snapshot = await AtomicFile.ReadSnapshotAsync(fs, path, CancellationToken.None).ConfigureAwait(true);
            payloads.Should().Contain(snapshot.Text, "最终内容必须完整等于某一个写者的载荷，不能是拼接/截断结果");
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ReadsDuringReplacement_NeverObservePartialContent() {
        var dir = CreateSandboxDir();
        var path = Path.Combine(dir, "hot.txt");
        await using var fs = new PhysicalFileSystem();
        var writer = new FileWriter(fs, new FileOperationConfig());

        try {
            await writer.WriteFileAsync(path, NewPayload(0), CancellationToken.None).ConfigureAwait(true);

            var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
            var writerTask = Task.Run(async () => {
                for (var i = 1; i <= 40; i++) {
                    var result = await writer.WriteFileAsync(path, NewPayload(i), CancellationToken.None).ConfigureAwait(true);
                    if (!result.Success) {
                        failures.Add(result.ErrorMessage ?? "unknown");
                    }
                }
            });

            var reads = 0;
            var readerTask = Task.Run(async () => {
                for (var i = 0; i < 200; i++) {
                    var snapshot = await AtomicFile.ReadSnapshotAsync(fs, path, CancellationToken.None).ConfigureAwait(true);
                    AssertComplete(snapshot.Text);
                    reads++;
                }
            });

            await Task.WhenAll(writerTask, readerTask).ConfigureAwait(true);
            failures.Should().BeEmpty("写者在读者并发时不得失败");
            reads.Should().Be(200);
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task DeleteRacesWithWrite_KeepsFileEitherWholeOrAbsent() {
        var dir = CreateSandboxDir();
        var path = Path.Combine(dir, "churn.txt");
        await using var fs = new PhysicalFileSystem();

        try {
            var writeTask = Task.Run(async () => {
                for (var i = 0; i < 15; i++) {
                    await AtomicFile.WriteAsync(fs, path, NewPayload(i), AtomicFile.Utf8NoBom, CancellationToken.None)
                        .ConfigureAwait(true);
                }
            });
            var deleteTask = Task.Run(async () => {
                for (var i = 0; i < 15; i++) {
                    await AtomicFile.DeleteAsync(fs, path, CancellationToken.None).ConfigureAwait(true);
                }
            });

            await Task.WhenAll(writeTask, deleteTask).ConfigureAwait(true);

            if (fs.FileExists(path)) {
                var snapshot = await AtomicFile.ReadSnapshotAsync(fs, path, CancellationToken.None).ConfigureAwait(true);
                AssertComplete(snapshot.Text);
            }
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }
}
