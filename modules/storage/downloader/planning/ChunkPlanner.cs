namespace Infrastructure.Network.Downloader.Planning;

/// <summary>
/// 分片规划器 — 根据 ContentLength + MaxThreads + ChunkSize 计算分片列表
/// <para>纯计算,无副作用,线程安全(静态方法)</para>
/// <para>分片大小自动钳制到 [1MB, 16MB],避免过大或过小</para>
/// </summary>
internal static class ChunkPlanner {
    /// <summary>最小分片大小:1MB(避免分片过小导致 HTTP 请求开销过大)</summary>
    internal static readonly long MinChunkSize = FeatureFlagCatalog.GetLong("ChunkPlanner.MinChunkSize"); // yaml默认 1048576

    /// <summary>最大分片大小:16MB(避免分片过大导致单线程下载时间长)</summary>
    internal static readonly long MaxChunkSize = FeatureFlagCatalog.GetLong("ChunkPlanner.MaxChunkSize"); // yaml默认 16777216

    /// <summary>自动并发的每片目标字节数:512KB — 低于此值再切分只会多付请求开销</summary>
    internal static readonly long AutoChunkTarget = FeatureFlagCatalog.GetLong("ChunkPlanner.AutoChunkTarget"); // yaml默认 524288

    /// <summary>自动并发下限:2(即使小文件也切两片,单流的上限就是一条 TCP 的窗口)</summary>
    internal static readonly int MinAutoThreads = FeatureFlagCatalog.GetInt("ChunkPlanner.MinAutoThreads"); // yaml默认 2

    /// <summary>自动并发上限:16(再多只是排队,且容易触发服务端二级限速)</summary>
    internal static readonly int MaxAutoThreads = FeatureFlagCatalog.GetInt("ChunkPlanner.MaxAutoThreads"); // yaml默认 16

    /// <summary>
    /// 自动并发度 — 按文件大小与可用 CPU 自适应,调用方 MaxThreads=0 时用它
    /// <para>规则:每片目标 512KB,并发 ∈ [2, 16],再按 Environment.ProcessorCount*2 收口;
    /// 小文件(415KB)得到 2 片,大文件(≥8MB)打满 16 片。</para>
    /// <para>纯计算、无 IO,可在探测拿到 ContentLength 之后调用。</para>
    /// </summary>
    /// <param name="contentLength">文件总字节数;未知或 &lt;=0 时返回 1(交给单流回退)</param>
    internal static int ResolveThreads(long contentLength) {
        if (contentLength <= 0)
            return 1;

        var bySize = (int)Math.Min(MaxAutoThreads, contentLength / AutoChunkTarget);
        var byCpu = Math.Max(MinAutoThreads, Environment.ProcessorCount * 2);
        return Math.Clamp(Math.Min(Math.Max(bySize, MinAutoThreads), byCpu), MinAutoThreads, MaxAutoThreads);
    }

    /// <summary>
    /// 规划分片列表
    /// </summary>
    /// <param name="contentLength">文件总字节数(必须 &gt; 0)</param>
    /// <param name="maxThreads">并发线程数(&gt;=1,1=单分片,&gt;1=多分片)</param>
    /// <param name="chunkSize">分片大小(null=自动 contentLength/maxThreads 钳制到 [minChunkSize,16MB])</param>
    /// <param name="minChunkSize">自动分片下限,默认 1MB;小文件由调用方调小后才能真正切分并发</param>
    /// <returns>分片列表,按 Index 升序,连续无间隙无重叠,覆盖 [0, contentLength-1]</returns>
    /// <exception cref="ArgumentOutOfRangeException">contentLength&lt;=0 或 maxThreads&lt;1 或 chunkSize&lt;=0</exception>
    internal static IReadOnlyList<DownloadChunk> Plan(
        long contentLength, int maxThreads, long? chunkSize = null, long? minChunkSize = null) {
        var minSize = minChunkSize ?? MinChunkSize;
        if (contentLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(contentLength), contentLength, "[DOWN007] contentLength 必须 > 0");
        if (maxThreads < 1)
            throw new ArgumentOutOfRangeException(nameof(maxThreads), maxThreads, "[DOWN003] maxThreads 必须 >= 1");
        if (chunkSize is { } cs && cs <= 0)
            throw new ArgumentOutOfRangeException(nameof(chunkSize), cs, "[DOWN004] chunkSize 必须 > 0");
        if (minSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(minChunkSize), minSize, "[DOWN011] minChunkSize 必须 > 0");

        if (maxThreads == 1)
            return [CreateChunk(0, 0, contentLength - 1)];

        var size = ComputeChunkSize(contentLength, maxThreads, chunkSize, minSize);

        var chunks = new List<DownloadChunk>();
        var index = 0;
        for (var start = 0L; start < contentLength; start += size, index++) {
            var end = Math.Min(start + size - 1, contentLength - 1);
            chunks.Add(CreateChunk(index, start, end));
        }

        return chunks;
    }

    /// <summary>
    /// 计算分片大小 — 自动模式钳制到 [minChunkSize, MaxChunkSize]
    /// </summary>
    private static long ComputeChunkSize(long contentLength, int maxThreads, long? chunkSize, long minChunkSize) {
        if (chunkSize is { } explicitSize)
            return explicitSize;

        var autoSize = contentLength / maxThreads;
        // 上限优先:调用方把 minChunkSize 设得比 MaxChunkSize 还大时不应抛异常,按 16MB 处理
        var lower = Math.Min(minChunkSize, MaxChunkSize);
        return Math.Clamp(autoSize, lower, MaxChunkSize);
    }

    private static DownloadChunk CreateChunk(int index, long start, long end) =>
        new() { Index = index, Start = start, End = end };
}