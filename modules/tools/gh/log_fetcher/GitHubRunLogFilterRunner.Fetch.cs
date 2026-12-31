internal sealed partial class GitHubRunLogFilterRunner {
    /// <summary>
    /// 统一多 job 日志下载 — 单 job 走缓存,多 job Channel 并行合并(Actor 邮箱模型)
    /// <para>并行时各 job 行交错合并到 Channel,总时间 ≈ max(各 job) 而非 sum</para>
    /// <para>AGENTS.md 死锁处理规范: Actor 邮箱模型(消息传递替代共享锁)</para>
    /// <para>日志缓存: 复用 IKvStore(LSM-Tree),key=gh:log:{jobId}(纯 jobId),value 经 JobLogCacheRecord 编码,首次下载→后续命中</para>
    /// <para>wantRefresh=true 时跳过缓存读(仍写缓存),用于 rerun 后避免脏数据</para>
    /// </summary>
    public async IAsyncEnumerable<string> DownloadJobsParallelAsync(
        string owner, string repo, string runId, IReadOnlyList<long> jobIds, bool wantRefresh,
        [EnumeratorCancellation] CancellationToken ct, int maxConcurrency = 0) {
        if (maxConcurrency <= 0) maxConcurrency = GetMaxConcurrency();
        if (jobIds.Count == 0) yield break;

        // 单 job: 走缓存(避免 Channel 开销)
        if (jobIds.Count == 1) {
            await foreach (var line in GetOrFetchJobLogsAsync(owner, repo, runId, jobIds[0], wantRefresh, ct).ConfigureAwait(false)) {
                yield return line;
            }
            yield break;
        }

        // 多 job: Channel 并行合并(Actor 邮箱模型),每个 job 走缓存
        // 并发限制参数化,避免 GitHub API 二级限速(对齐旧系统 TryDownloadJobsAsync)
        // 批量写入: 每 256 行一批,把「每行一次 SemaphoreSlim 等待 + 续体调度」压成 1/256
        var LineBatchSize = FeatureFlagCatalog.GetInt("GitHubRunLogFilterRunner.LineBatchSize"); // yaml默认 256
        var channel = Channel.CreateBounded<List<string>>(new BoundedChannelOptions(64) {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
        var writer = channel.Writer;
        var nextJobIndex = new[] { -1 };

        var jobWorkerCount = Math.Clamp(maxConcurrency, 1, jobIds.Count);
        var tasks = Enumerable.Range(0, jobWorkerCount)
            .Select(_ => RunJobWorkerAsync(owner, repo, runId, jobIds, wantRefresh, writer, nextJobIndex, LineBatchSize, ct))
            .ToArray();

        // 后台等待所有完成后关闭 channel(不阻塞调用方 yield)
        _ = FireAndForgetTask<Unit>.Run(async ct => {
            try {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            } finally {
                writer.TryComplete();
            }
        }, "gh-log-channel-close");

        await foreach (var batch in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) {
            for (var i = 0; i < batch.Count; i++) yield return batch[i];
        }
    }

    private async Task RunJobWorkerAsync(
        string owner, string repo, string runId, IReadOnlyList<long> jobIds, bool wantRefresh,
        ChannelWriter<List<string>> writer, int[] nextJobIndex, int lineBatchSize, CancellationToken ct) {
        while (true) {
            var index = Interlocked.Increment(ref nextJobIndex[0]);
            if (index >= jobIds.Count) return;
            var jobId = jobIds[index];
            // 每 job 独立攒批: job 结束就 flush,不把短 job 的行压在最后才发(保持逐 job 的流式时延)
            var batch = new List<string>(lineBatchSize);
            var canceled = false;
            try {
                await foreach (var line in GetOrFetchJobLogsAsync(owner, repo, runId, jobId, wantRefresh, ct).ConfigureAwait(false)) {
                    batch.Add(line);
                    if (batch.Count >= lineBatchSize) {
                        await writer.WriteAsync(batch, ct).ConfigureAwait(false);
                        batch = new List<string>(lineBatchSize);
                    }
                }
            } catch (OperationCanceledException) {
                canceled = true;   // 取消: 静默退出,channel 由外部完成
            } catch (Exception ex) {
                batch.Add($"[ERROR] job {jobId}: {ex.Message}");
            }

            if (batch.Count > 0) {
                if (canceled) writer.TryWrite(batch);          // 读端可能已走,TryWrite 不阻塞不抛
                else await writer.WriteAsync(batch, ct).ConfigureAwait(false);
            }
            if (canceled) return;
        }
    }

    /// <summary>
    /// 获取单个 job 日志 — 优先命中 IKvStore(LSM-Tree)缓存,未命中则下载并写入缓存
    /// <para>key=gh:log:{jobId}(纯 jobId 不拼接 runId),value 由 JobLogCacheRecord 编码（runId/expiry 头 + UTF-8 日志）</para>
    /// <para>runId 存 value 头部供 TryGetRunIdByJobIdAsync 反查;淘汰时间由 LSM 内置 TTL 管理</para>
    /// <para>CI job 日志只读不可变: 首次写入后不再覆盖,仅 wantRefresh 强制刷新可覆盖</para>
    /// <para>wantRefresh=true 时跳过缓存读(仍写缓存),用于 rerun 后避免脏数据</para>
    /// </summary>
    public async IAsyncEnumerable<string> GetOrFetchJobLogsAsync(
        string owner, string repo, string runId, long jobId, bool wantRefresh,
        [EnumeratorCancellation] CancellationToken ct) {
        var runIdValue = long.Parse(runId);
        var timer = GhTimingTracker.CurrentTimer.Value;

        // 1. 查 LSM 缓存(wantRefresh 时跳过)
        if (!wantRefresh && _cache.IsAvailable) {
            var t0 = Stopwatch.GetTimestamp();
            var cached = await _cache.TryGetJobLogAsync(jobId, ct).ConfigureAwait(false);
            timer?.AddLsmRead(Stopwatch.GetTimestamp() - t0);
            if (JobLogCacheRecord.TryDecode(cached, out var record)) {
                timer?.RecordHit();
                var t1 = Stopwatch.GetTimestamp();
                foreach (var line in ParseCachedLines(record.LogContent)) yield return line;
                timer?.AddParse(Stopwatch.GetTimestamp() - t1);
                yield break;
            }
        }
        timer?.RecordMiss();

        // 缓存未命中: 边下边发(不等整个 job 下完),同时把 UTF-8 字节累进单块缓冲供落缓存
        // 旧实现: List<string> 全量攒 + string.Join 拼大串 + GetBytes 再拷一份 → 单 job 峰值 3 份日志
        var buffer = new ArrayBufferWriter<byte>(64 * 1024);
        var completed = false;
        var tNet = Stopwatch.GetTimestamp();
        try {
            await foreach (var line in _apiClient.GetJobLogsAsync(owner, repo, jobId, ct).ConfigureAwait(false)) {
                var dst = buffer.GetSpan(Encoding.UTF8.GetMaxByteCount(line.Length) + 1);
                var written = Encoding.UTF8.GetBytes(line, dst);
                dst[written] = (byte)'\n';
                buffer.Advance(written + 1);
                yield return line;
            }
            completed = true;
        } finally {
            timer?.AddNetwork(Stopwatch.GetTimestamp() - tNet);
        }

        // 3. 写入 LSM 缓存(仅完整枚举时写,消费方中途 break 不落截断日志)
        if (completed && _cache.IsAvailable && buffer.WrittenCount > 0) {
            var tWrite = Stopwatch.GetTimestamp();
            await _cache.WriteJobLogAsync(jobId, runIdValue, buffer.WrittenSpan.ToArray(), ct).ConfigureAwait(false);
            timer?.AddLsmWrite(Stopwatch.GetTimestamp() - tWrite);
        }
    }

    /// <summary>反查索引 TTL — PR→run-id 映射可能随新 push 变化,5 分钟过期;SHA→run-id 固定用 CacheTtl(7天)</summary>
    internal static readonly TimeSpan RunIdReverseLookupTtl = FeatureFlagCatalog.GetTimeSpan("GitHubRunLogFilterRunner.RunIdReverseLookupTtlMs");

    /// <summary>反查 PR → run-id — key=gh:runid:pr:{prNumber},命中则跳过 API 调用</summary>
    public async Task<string?> TryGetRunIdByPrAsync(int prNumber, CancellationToken ct) {
        if (!_cache.IsAvailable) return null;
        return await _cache.TryGetRunIdByPrAsync(prNumber, ct).ConfigureAwait(false);
    }

    /// <summary>写入 PR → run-id 反查索引 — key=gh:runid:pr:{prNumber},TTL 5 分钟(新 push 可能产生新 run)</summary>
    public async Task WriteRunIdByPrAsync(int prNumber, string runId, CancellationToken ct) {
        if (!_cache.IsAvailable) return;
        await _cache.WriteRunIdByPrAsync(prNumber, runId, ct).ConfigureAwait(false);
    }

    /// <summary>反查 SHA → run-id — key=gh:runid:sha:{headSha},命中则跳过 API 调用</summary>
    public async Task<string?> TryGetRunIdByShaAsync(string headSha, CancellationToken ct) {
        if (!_cache.IsAvailable) return null;
        return await _cache.TryGetRunIdByShaAsync(headSha, ct).ConfigureAwait(false);
    }

    /// <summary>写入 SHA → run-id 反查索引 — key=gh:runid:sha:{headSha},TTL 7 天(SHA 固定,run-id 不变)</summary>
    public async Task WriteRunIdByShaAsync(string headSha, string runId, CancellationToken ct) {
        if (!_cache.IsAvailable) return;
        await _cache.WriteRunIdByShaAsync(headSha, runId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取整个 Run 日志 — 优先命中 IKvStore(LSM-Tree)缓存,未命中则下载并写入缓存
    /// <para>key=gh:log:{runId}:run,value=日志全文(UTF-8),首次下载→后续命中避免重复下载</para>
    /// <para>wantRefresh=true 时跳过缓存读(仍写缓存),用于 rerun 后避免脏数据</para>
    /// </summary>
    public async IAsyncEnumerable<string> GetOrFetchRunLogsAsync(
        string owner, string repo, string runId, bool wantRefresh,
        [EnumeratorCancellation] CancellationToken ct) {
        var cacheKey = Encoding.UTF8.GetBytes($"gh:log:{runId}:run");
        var timer = GhTimingTracker.CurrentTimer.Value;

        // 1. 查 LSM 缓存(wantRefresh 时跳过)
        if (!wantRefresh && _cache.IsAvailable) {
            var t0 = Stopwatch.GetTimestamp();
            var cached = await _cache.TryGetRunLogAsync(runId, ct).ConfigureAwait(false);
            timer?.AddLsmRead(Stopwatch.GetTimestamp() - t0);
            if (cached is not null) {
                timer?.RecordHit();
                var t1 = Stopwatch.GetTimestamp();
                foreach (var line in ParseCachedLines(cached.AsMemory())) yield return line;
                timer?.AddParse(Stopwatch.GetTimestamp() - t1);
                yield break;
            }
        }
        timer?.RecordMiss();

        // 2. 缓存未命中: 边下载边编码进单块 UTF-8 缓冲(旧实现 List<string> + string.Join + GetBytes 共 3 份副本)
        var buffer = new ArrayBufferWriter<byte>(64 * 1024);
        var lineCount = 0;
        var tNet = Stopwatch.GetTimestamp();
        await foreach (var line in _apiClient.GetRunLogsAsync(owner, repo, long.Parse(runId), ct).ConfigureAwait(false)) {
            var dst = buffer.GetSpan(Encoding.UTF8.GetMaxByteCount(line.Length) + 1);
            var offset = 0;
            if (lineCount > 0) dst[offset++] = (byte)'\n';
            offset += Encoding.UTF8.GetBytes(line, dst[offset..]);
            buffer.Advance(offset);
            lineCount++;
        }
        timer?.AddNetwork(Stopwatch.GetTimestamp() - tNet);

        // 3. 写入 LSM 缓存
        if (_cache.IsAvailable && lineCount > 0) {
            var tWrite = Stopwatch.GetTimestamp();
            await _cache.WriteRunLogAsync(runId, buffer.WrittenSpan.ToArray(), ct).ConfigureAwait(false);
            timer?.AddLsmWrite(Stopwatch.GetTimestamp() - tWrite);
        }

        // 4. 逐行 yield — 按 \n 边界从缓冲重新切分(与原 List 逐行序列一致)
        foreach (var line in ParseAllLines(buffer.WrittenMemory, lineCount)) {
            yield return line;
        }
    }

    /// <summary>按 \n 边界从缓冲切出 lineCount 行(保留空行) — 与写入缓存的 join('\n') 布局一一对应</summary>
    private static IEnumerable<string> ParseAllLines(ReadOnlyMemory<byte> memory, int lineCount) {
        if (lineCount <= 0) yield break;
        var start = 0;
        for (var remaining = 1; remaining < lineCount; remaining++) {
            var rest = memory[start..];
            var idx = rest.Span.IndexOf((byte)'\n');
            if (idx < 0) {
                yield return Encoding.UTF8.GetString(rest.Span);
                yield break;
            }
            yield return Encoding.UTF8.GetString(rest.Span[..idx]);
            start += idx + 1;
        }
        yield return Encoding.UTF8.GetString(memory[start..].Span);
    }

    /// <summary>解析缓存字节为逐行字符串(跳过空行) — 调用方传入已去掉头部偏移的日志正文</summary>
    /// <para>直接在 byte 上找换行再逐行解码 — 旧实现先 GetString 出整份 40MB 大串(LOH),再切片复制,
    /// 单次日志读取额外产生 2 倍于日志大小的托管分配。现在只有每行字符串本身</para>
    private static IEnumerable<string> ParseCachedLines(ReadOnlyMemory<byte> memory) {
        var start = 0;
        while (start < memory.Length) {
            var idx = memory.Span[start..].IndexOf((byte)'\n');
            if (idx < 0) {
                yield return Encoding.UTF8.GetString(memory.Span[start..]);
                yield break;
            }
            if (idx > 0) yield return Encoding.UTF8.GetString(memory.Span.Slice(start, idx));
            start += idx + 1;
        }
    }

}
