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

    [Fact]
    public async Task Write_CancelledBeforeCommit_KeepsOriginalAndNoTempFile() {
        var dir = CreateSandboxDir();
        var path = Path.Combine(dir, "cancel.txt");
        await using var fs = new PhysicalFileSystem();

        try {
            await fs.WriteAllTextAsync(path, "original", AtomicFile.Utf8NoBom, CancellationToken.None)
                .ConfigureAwait(true);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Func<Task> act = async () => await AtomicFile
                .WriteAsync(fs, path, "replacement", AtomicFile.Utf8NoBom, cts.Token)
                .ConfigureAwait(true);

            await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(true);
            var snapshot = await AtomicFile.ReadSnapshotAsync(fs, path, CancellationToken.None).ConfigureAwait(true);
            snapshot.Text.Should().Be("original", "取消后目标文件必须保持旧内容");
            Directory.GetFiles(dir, "*.tmp").Should().BeEmpty("失败/取消路径必须清理临时文件");
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Linux 上大小写不同的路径是不同文件；MultiLease 不得按 OrdinalIgnoreCase 把目标路径折叠掉。
    /// 红场在 Linux CI：旧实现只锁源路径，目标路径已被外部租约占用仍会复制成功。
    /// Windows 上大小写不敏感、去重本就正确，因此跳过。
    /// </summary>
    [Fact]
    public async Task CopyWithCaseDifferingPaths_LocksBothPathsOnCaseSensitiveFileSystem() {
        if (OperatingSystem.IsWindows()) return;

        var dir = CreateSandboxDir();
        var source = Path.Combine(dir, "payload.txt");
        var dest = Path.Combine(dir, "PAYLOAD.TXT");
        await using var fs = new PhysicalFileSystem();

        try {
            await fs.WriteAllTextAsync(source, NewPayload(1), AtomicFile.Utf8NoBom, CancellationToken.None)
                .ConfigureAwait(true);

            using var external = await CrossProcessLock
                .AcquireAsync(Path.GetFullPath(dest), TimeSpan.Zero, CancellationToken.None, fs: fs)
                .ConfigureAwait(true);

            Func<Task> act = async () => await AtomicFile
                .CopyAsync(fs, source, dest, CancellationToken.None)
                .ConfigureAwait(true);

            await act.Should().ThrowAsync<TimeoutException>("目标路径也必须被租约覆盖")
                .ConfigureAwait(true);
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// 租约必须跟随注入的文件系统 — 这是 CI 上真实红过的回归点：
    /// AtomicFile 曾用默认物理文件系统加租约、内容却写进注入的 IFileSystem，
    /// 内存文件系统测试里路径形如 /test/x.txt，Linux 上 /test 不可写 → 整条写入失败。
    /// </summary>
    [Fact]
    public async Task LeaseFollowsInjectedFileSystem_LeavesNoPhysicalArtifacts() {
        // 唯一目录名：若租约走默认物理文件系统，磁盘上必然出现该目录
        var marker = "__jcc_lease_fs_" + Guid.NewGuid().ToString("N");
        var virtualPath = "/" + marker + "/payload.txt";
        var physicalDir = Path.GetDirectoryName(Path.GetFullPath(virtualPath))
            ?? throw new InvalidOperationException("虚拟路径缺少父目录，测试前置条件不成立");
        await using var fs = new InMemoryFileSystem();

        try {
            await AtomicFile.WriteAsync(fs, virtualPath, NewPayload(1), AtomicFile.Utf8NoBom, CancellationToken.None)
                .ConfigureAwait(true);

            (await fs.ReadAllTextAsync(virtualPath).ConfigureAwait(true)).Should().Be(NewPayload(1));
            fs.FileExists(virtualPath + ".jcclease").Should().BeFalse("租约释放后不得残留");
            Directory.Exists(physicalDir).Should().BeFalse("租约文件必须写在注入的文件系统里，不得落到物理磁盘");
        } finally {
            if (Directory.Exists(physicalDir)) Directory.Delete(physicalDir, recursive: true);
        }
    }
}
