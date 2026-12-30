namespace Downloader.Tests;

/// <summary>
/// DownloadSession 状态流转测试 — 验证 Pause/Resume/资源变更/大文件并发
/// <para>用 DelayedStubHandler 确保下载进行中可 Pause,零真实网络</para>
/// </summary>
[Collection(ProxyEnvCollection.Name)]
public sealed class DownloadSessionStateTransitionTests {
    private const string Url = "https://example.com/file.bin";
    private const string TargetFile = "/tmp/file.bin";

    // === Pause: Downloading → Paused ===

    [Fact]
    public async Task Pause_FromDownloading_ToPaused() {
        var getStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = CreateDelayedHandler(1024, delayMs: 2000, etag: "\"etag1\"", getStarted);
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        await using var session = downloader.StartDownload(Url, TargetFile, new DownloadOptions { MaxThreads = 1 });
        await WaitDownloadingAndPauseAsync(session, getStarted);

        session.State.Should().Be(DownloadState.Paused);
    }

    // === Resume: Paused → Downloading → Completed ===

    [Fact]
    public async Task Resume_FromPaused_ToCompleted() {
        var data = Enumerable.Range(0, 1024).Select(i => (byte)i).ToArray();
        var getStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = CreateDelayedHandlerWithData(data, delayMs: 2000, etag: "\"etag1\"", getStarted);
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        await using var session = downloader.StartDownload(Url, TargetFile, new DownloadOptions { MaxThreads = 1 });
        await WaitDownloadingAndPauseAsync(session, getStarted);
        session.State.Should().Be(DownloadState.Paused);

        await session.ResumeAsync();
        var result = await session.WaitForCompletionAsync();

        result.Success.Should().BeTrue();
        result.FinalState.Should().Be(DownloadState.Completed);
        (await fs.ReadAllBytes(TargetFile)).Should().Equal(data);
    }

    // === 资源变更:ETag 不匹配 → 重新下载 ===

    [Fact]
    public async Task Resume_ResourceChanged_RetDownloadsAndCompletes() {
        var data = Enumerable.Range(0, 512).Select(i => (byte)i).ToArray();
        var etag = "\"etag1\"";
        var getStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new DelayedStubHandler(async (req, ct) => {
            if (req.Method == HttpMethod.Head)
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Headers = { AcceptRanges = { "bytes" }, ETag = new EntityTagHeaderValue(etag) },
                    Content = new ByteArrayContent([]) { Headers = { ContentLength = data.Length } }
                };
            getStarted.TrySetResult();
            await Task.Delay(2000, ct);
            return RangeResponseFromData(req, data);
        });
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        await using var session = downloader.StartDownload(Url, TargetFile, new DownloadOptions { MaxThreads = 1 });
        await WaitDownloadingAndPauseAsync(session, getStarted);

        etag = "\"etag2\"";

        await session.ResumeAsync();
        var result = await session.WaitForCompletionAsync();

        result.Success.Should().BeTrue();
        result.FinalState.Should().Be(DownloadState.Completed);
        (await fs.ReadAllBytes(TargetFile)).Should().Equal(data);
    }

    // === 大文件多线程并发 ===

    [Fact]
    public async Task LargeFile_MultiThread_ContentCorrect() {
        var data = Enumerable.Range(0, 256 * 1024).Select(i => (byte)(i % 256)).ToArray();
        var (downloader, fs) = CreateDownloaderWithData(data);

        await using var session = downloader.StartDownload(Url, TargetFile, new DownloadOptions { MaxThreads = 8 });
        var result = await session.WaitForCompletionAsync();

        result.Success.Should().BeTrue();
        result.TotalBytes.Should().Be(256 * 1024);
        (await fs.ReadAllBytes(TargetFile)).Should().Equal(data);
    }

    // === Pause 后元数据已保存 ===

    /// <summary>Pause 后元数据已保存 — Retry16 外壳（flaky 根治，AGENTS 规范）
    /// <para>CI 高压下 ThreadPool 调度可饿死 GET 发出链超过单轮 10s 信号窗（run 39656665694 实证），
    /// 每轮全新 session/handler 最多 16 次，任一轮走通即过；全部超时才判红。</para></summary>
    [Fact]
    [Trait("Category", "Flaky")]
    public async Task Pause_PersistsMetadata_Retry16Times() {
        for (var attempt = 0; attempt < 16; attempt++) {
            if (await TryPausePersistsMetadataOnceAsync()) {
                return;
            }
        }
        throw new Xunit.Sdk.XunitException("16次重试均失败: GET 信号窗内未能进入 Downloading 并 Pause（调度饿死超窗）");
    }

    /// <summary>单轮 Pause 元数据验证 — false = 本轮超时（调度饿死，非断言失败）</summary>
    private static async Task<bool> TryPausePersistsMetadataOnceAsync() {
        var getStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = CreateDelayedHandler(1024, delayMs: 2000, etag: "\"etag1\"", getStarted);
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        await using var session = downloader.StartDownload(Url, TargetFile, new DownloadOptions { MaxThreads = 1 });
        try {
            await WaitDownloadingAndPauseAsync(session, getStarted);
        } catch (TimeoutException) {
            return false;
        }

        var metaPath = MetadataStore.GetMetadataPath(FilePath.From(TargetFile));
        fs.FileExists(metaPath.Value).Should().BeTrue("Pause 后应持久化 .meta.json 供 Resume 恢复");
        return true;
    }

    // === 辅助 ===

    /// <summary>
    /// 纵深防御组合拳 — 确定性等待下载进入 Downloading 状态后 Pause
    /// <para>第一层：信号确认 GET 请求已发出（不依赖 Task.Delay 时序赛跑）</para>
    /// <para>第二层：状态轮询 + 二进制指数退避重试16次（1,2,4,8...ms），容错 ThreadPool 调度抖动</para>
    /// <para>第三层：16次仍非 Downloading → 明确报错（以太网冲突退避语义，不挂死不静默通过）</para>
    /// <para>第四层：信号 10s 超时保护，GET 永不发出时明确报错而非挂死</para>
    /// </summary>
    private static async Task WaitDownloadingAndPauseAsync(IDownloadSession session, TaskCompletionSource getStarted) {
        await getStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var backoffMs = 1;
        for (var attempt = 0; attempt < 16; attempt++) {
            if (session.State == DownloadState.Downloading) break;
            await Task.Delay(backoffMs);
            backoffMs = Math.Min(backoffMs * 2, 1024);
        }
        session.State.Should().Be(DownloadState.Downloading, "GET 已发出但16次指数退避后状态仍非 Downloading，疑似状态机 bug");
        await session.PauseAsync();
    }

    private static (RangeDownloader downloader, InMemoryFileSystem fs) CreateDownloaderWithData(byte[] data) {
        var handler = new StubHandler(req => {
            if (req.Method == HttpMethod.Head)
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Headers = { AcceptRanges = { "bytes" } },
                    Content = new ByteArrayContent([]) { Headers = { ContentLength = data.Length } }
                };
            return RangeResponseFromData(req, data);
        });
        var fs = new InMemoryFileSystem();
        return (new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs), fs);
    }

    private static DelayedStubHandler CreateDelayedHandler(int length, int delayMs, string etag, TaskCompletionSource? getStarted = null) {
        var data = new byte[length];
        return new DelayedStubHandler(async (req, ct) => {
            if (req.Method == HttpMethod.Head)
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Headers = { AcceptRanges = { "bytes" }, ETag = new EntityTagHeaderValue(etag) },
                    Content = new ByteArrayContent([]) { Headers = { ContentLength = length } }
                };
            getStarted?.TrySetResult();
            await Task.Delay(delayMs, ct);
            return RangeResponseFromData(req, data);
        });
    }

    private static DelayedStubHandler CreateDelayedHandlerWithData(byte[] data, int delayMs, string etag, TaskCompletionSource? getStarted = null) {
        return new DelayedStubHandler(async (req, ct) => {
            if (req.Method == HttpMethod.Head)
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Headers = { AcceptRanges = { "bytes" }, ETag = new EntityTagHeaderValue(etag) },
                    Content = new ByteArrayContent([]) { Headers = { ContentLength = data.Length } }
                };
            getStarted?.TrySetResult();
            await Task.Delay(delayMs, ct);
            return RangeResponseFromData(req, data);
        });
    }

    private static HttpResponseMessage RangeResponseFromData(HttpRequestMessage req, byte[] data) {
        var rangeHeader = req.Headers.Range
            ?? throw new InvalidOperationException("请求未携带 Range 头");
        var range = rangeHeader.Ranges.First();
        var start = (int)(range.From ?? 0);
        var end = (int)(range.To ?? data.Length - 1);
        var length = end - start + 1;
        var chunk = new byte[length];
        Array.Copy(data, start, chunk, 0, length);
        return new HttpResponseMessage(HttpStatusCode.PartialContent) {
            Content = new ByteArrayContent(chunk)
        };
    }

    private sealed class StubHandler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        internal StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_handler(request));
    }

    private sealed class DelayedStubHandler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        internal DelayedStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }
}