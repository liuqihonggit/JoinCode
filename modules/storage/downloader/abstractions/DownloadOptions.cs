namespace Infrastructure.Network.Downloader;

/// <summary>
/// 下载选项 — 控制并发度、断点续传、分片大小、超时等
/// <para>MaxThreads=1 时单线程顺序下载;>1 时用 PLINQ 并发分片</para>
/// </summary>
public sealed class DownloadOptions {
    /// <summary>
    /// 并发分片数:0=自动(按文件大小自适应,见 ChunkPlanner.ResolveThreads),1=单线程顺序,>1=指定并发。
    /// <para>默认 0 —— 默认就走分片并行。协议不支持 Range 时由 DownloadSession 自动降级为单流。</para>
    /// </summary>
    public int MaxThreads { get; init; }

    /// <summary>是否启用断点续传:true=检查 .meta.json 并恢复,false=总是重头下载。默认 true</summary>
    public bool Resume { get; init; } = true;

    /// <summary>分片大小:null=自动(totalLength/maxThreads,钳制到 [MinChunkSize,16MB])。默认 null</summary>
    public ByteSize? ChunkSize { get; init; }

    /// <summary>
    /// 自动分片的下限 — 默认 64KB。
    /// <para>小文件必须调小此值才能真正并发:1MB 下限会让 415KB 的 CI 日志无论 MaxThreads 多大
    /// 都只规划出 1 个分片,并发完全失效(实测表现为"分片数越大越慢",因为只多付了探测/合并开销)。</para>
    /// </summary>
    public ByteSize MinChunkSize { get; init; } = ByteSize.FromKilobytes(64);

    /// <summary>单分片 HTTP 请求超时。默认 100s</summary>
    public TimeSpan Timeout { get; init; } = FeatureFlagCatalog.GetTimeSpan("DownloadOptions.TimeoutMs");

    /// <summary>
    /// 期望的 Content-Length,用于校验(不匹配则报错)。null=不校验
    /// </summary>
    public ByteSize? ExpectedContentLength { get; init; }

    /// <summary>
    /// 自适应直取模式: 首次请求直接 GET(跟随重定向,只读响应头) —
    /// 小文件直接从该响应流写盘(不再为 HEAD 探测多付一轮 RTT);
    /// 大文件且支持 Range 时改走并行分片,分片直连重定向后的最终地址(省去每片一次 302)。
    /// <para>仅在 Resume=false 时生效(续传需要先探测元数据);默认 false 保持既有 HEAD 探测流程。</para>
    /// </summary>
    public bool AdaptiveDirect { get; init; }

    /// <summary>自适应直取切换并行分片的文件大小阈值(字节): 低于该值单流写完。默认 256KB</summary>
    public ByteSize AdaptiveShardThreshold { get; init; } = ByteSize.FromBytes(262144);

    /// <summary>元数据持久化频率:每下载 N 字节刷新一次 .meta.json。默认 64KB</summary>
    public ByteSize MetadataFlushInterval { get; init; } = ByteSize.FromKilobytes(64);

    /// <summary>
    /// 代理 URL(如 http://127.0.0.1:7890)— 优先级最高,非空时使用此代理
    /// <para>null 时按优先级回退:HTTPS_PROXY/HTTP_PROXY 环境变量 → VPN/代理路由识别</para>
    /// </summary>
    public string? ProxyUrl { get; init; }

    /// <summary>
    /// 自定义请求头 — 注入到每个分片 HTTP 请求(含探测 HEAD/GET)
    /// <para>用途:GitHub Bearer token、User-Agent 等鉴权/标识头</para>
    /// <para>注:重定向时 HttpClient 会自动 strip Authorization 头(GitHub artifact 302 场景安全)</para>
    /// <para>空字典=不附加自定义头</para>
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>校验 MaxThreads 合法性(0=自动,>=1 为显式并发)</summary>
    public void Validate() {
        if (MaxThreads < 0)
            throw new ArgumentOutOfRangeException(nameof(MaxThreads), MaxThreads, "[DOWN003] MaxThreads 必须 >= 0(0=自动)");
        if (ChunkSize is { } cs && cs.IsZero)
            throw new ArgumentOutOfRangeException(nameof(ChunkSize), cs.Value, "[DOWN004] ChunkSize 必须 > 0");
        if (MinChunkSize.IsZero)
            throw new ArgumentOutOfRangeException(nameof(MinChunkSize), MinChunkSize.Value, "[DOWN011] MinChunkSize 必须 > 0");
        if (MetadataFlushInterval.IsZero)
            throw new ArgumentOutOfRangeException(nameof(MetadataFlushInterval), MetadataFlushInterval.Value, "[DOWN005] MetadataFlushInterval 必须 > 0");
        if (AdaptiveShardThreshold.IsZero)
            throw new ArgumentOutOfRangeException(nameof(AdaptiveShardThreshold), AdaptiveShardThreshold.Value, "[DOWN012] AdaptiveShardThreshold 必须 > 0");
    }
}