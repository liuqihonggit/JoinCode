namespace Downloader.Tests;

/// <summary>
/// 自适应直取模式测试 — 小文件单请求直写(不 HEAD)、大文件分片直连重定向最终地址并剥离敏感头
/// </summary>
[Collection(ProxyEnvCollection.Name)]
public sealed class AdaptiveDirectDownloadTests {
    private const string Url = "https://api.example.com/repos/o/r/actions/jobs/42/logs";
    private const string BlobUrl = "https://blob.example.net/signed/log?token=abc";
    private const string FilePath = "/tmp/adaptive-log";

    /// <summary>小文件(低于分片阈值): 只发一次 GET,不发 HEAD,直接从响应体写盘</summary>
    [Fact]
    public async Task AdaptiveDirect_SmallFile_SingleGetWithoutHead() {
        var data = Enumerable.Range(0, 512).Select(i => (byte)i).ToArray();
        var requests = new List<HttpRequestMessage>();
        var handler = new StubHandler(req => {
            requests.Add(req);
            var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                RequestMessage = req,
                Content = new ByteArrayContent(data) { Headers = { ContentLength = data.Length } },
            };
            resp.Headers.AcceptRanges.Add("bytes");
            return resp;
        });
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        var options = new DownloadOptions { AdaptiveDirect = true, Resume = false, AdaptiveShardThreshold = ByteSize.FromBytes(4096), MaxThreads = 4 };
        await using var session = downloader.StartDownload(Url, FilePath, options);
        var result = await session.WaitForCompletionAsync();

        result.Success.Should().BeTrue($"下载失败原因: {result.ErrorMessage}");
        result.FinalState.Should().Be(DownloadState.Completed);
        requests.Should().ContainSingle("小文件只应有首请求,不再发 HEAD 探测");
        requests[0].Method.Should().Be(HttpMethod.Get);
        (await fs.ReadAllBytes(FilePath)).Should().Equal(data);
    }

    /// <summary>大文件: 首请求带鉴权拿元信息,分片请求直连重定向后的 blob 地址且不带 Authorization</summary>
    [Fact]
    public async Task AdaptiveDirect_LargeFile_ShardsDirectToResolvedUrlWithoutAuth() {
        var data = Enumerable.Range(0, 10240).Select(i => (byte)(i % 251)).ToArray();
        var blobUri = new Uri(BlobUrl);
        var rangeRequests = new List<HttpRequestMessage>();
        var initialAuth = new List<string?>();
        var handler = new StubHandler(req => {
            if (req.RequestUri == blobUri) {
                rangeRequests.Add(req);
                return BuildPartial(req, data);
            }
            initialAuth.Add(HeaderValue(req, "Authorization"));
            var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, blobUri),
                Content = new ByteArrayContent([]) { Headers = { ContentLength = data.Length } },
            };
            resp.Headers.AcceptRanges.Add("bytes");
            return resp;
        });
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        var options = new DownloadOptions {
            AdaptiveDirect = true,
            Resume = false,
            AdaptiveShardThreshold = ByteSize.FromBytes(4096),
            MinChunkSize = ByteSize.FromBytes(1024),
            MaxThreads = 4,
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer secret", ["User-Agent"] = "jcc" },
        };
        await using var session = downloader.StartDownload(Url, FilePath, options);
        var result = await session.WaitForCompletionAsync();

        result.Success.Should().BeTrue($"下载失败原因: {result.ErrorMessage}");
        (await fs.ReadAllBytes(FilePath)).Should().Equal(data);
        initialAuth.Should().Equal("Bearer secret");
        rangeRequests.Should().HaveCountGreaterThanOrEqualTo(2, "分片阈值/最小分片决定至少 2 片");
        rangeRequests.Should().OnlyContain(r => r.Headers.Range != null);
        rangeRequests.Should().OnlyContain(r => HeaderValue(r, "Authorization") == null, "跨源分片不得携带 Authorization");
        rangeRequests.Should().OnlyContain(r => HeaderValue(r, "User-Agent") == "jcc", "非敏感头保留");
    }

    /// <summary>大文件但不支持 Range: 仍走单请求流式写盘,不额外分片</summary>
    [Fact]
    public async Task AdaptiveDirect_NoRange_LargeFile_StreamsSingleGet() {
        var data = new byte[8192];
        var requests = new List<HttpRequestMessage>();
        var handler = new StubHandler(req => {
            requests.Add(req);
            return new HttpResponseMessage(HttpStatusCode.OK) {
                RequestMessage = req,
                Content = new ByteArrayContent(data) { Headers = { ContentLength = data.Length } },
            };
        });
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        var options = new DownloadOptions { AdaptiveDirect = true, Resume = false, AdaptiveShardThreshold = ByteSize.FromBytes(1024), MaxThreads = 4 };
        await using var session = downloader.StartDownload(Url, FilePath, options);
        var result = await session.WaitForCompletionAsync();

        result.Success.Should().BeTrue($"下载失败原因: {result.ErrorMessage}");
        requests.Should().ContainSingle();
        requests[0].Headers.Range.Should().BeNull();
        (await fs.ReadAllBytes(FilePath)).Should().Equal(data);
    }

    /// <summary>开启续传时忽略自适应直取(续传需要先 HEAD 探测元数据)</summary>
    [Fact]
    public async Task AdaptiveDirect_ResumeEnabled_FallsBackToHeadProbe() {
        var data = Enumerable.Range(0, 512).Select(i => (byte)i).ToArray();
        var requests = new List<HttpRequestMessage>();
        var handler = new StubHandler(req => {
            requests.Add(req);
            if (req.Method == HttpMethod.Head)
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    RequestMessage = req,
                    Content = new ByteArrayContent([]) { Headers = { ContentLength = data.Length } },
                };
            return new HttpResponseMessage(HttpStatusCode.OK) {
                RequestMessage = req,
                Content = new ByteArrayContent(data) { Headers = { ContentLength = data.Length } },
            };
        });
        await using var fs = new InMemoryFileSystem();
        await using var downloader = new RangeDownloader(new TestHttpClientProvider(new HttpClient(handler)), fs);

        var options = new DownloadOptions { AdaptiveDirect = true, Resume = true, MaxThreads = 1 };
        await using var session = downloader.StartDownload(Url, FilePath, options);
        var result = await session.WaitForCompletionAsync();

        result.Success.Should().BeTrue($"下载失败原因: {result.ErrorMessage}");
        requests.Should().Contain(r => r.Method == HttpMethod.Head);
        (await fs.ReadAllBytes(FilePath)).Should().Equal(data);
    }

    // === 辅助 ===

    private static HttpResponseMessage BuildPartial(HttpRequestMessage req, byte[] data) {
        var range = req.Headers.Range?.Ranges.First() ?? throw new Xunit.Sdk.XunitException("期望 Range 请求头");
        var start = (int)(range.From ?? 0);
        var end = (int)(range.To ?? data.Length - 1);
        var slice = data[start..(end + 1)];
        return new HttpResponseMessage(HttpStatusCode.PartialContent) {
            RequestMessage = req,
            Content = new ByteArrayContent(slice) { Headers = { ContentLength = slice.Length } },
        };
    }

    private static string? HeaderValue(HttpRequestMessage req, string name) =>
        req.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    private sealed class StubHandler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        internal StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_handler(request));
    }
}
