namespace JoinCode.Rg;

/// <summary>按职责从 RgSubCommand.cs 提取。</summary>
internal static class RgStreamRunner {
    /// <summary>猜测 stdin 时的等待上限：超时即判定「没有管道数据」，报错退出而不是挂死。</summary>
    internal static readonly TimeSpan InferredStdinTimeout = FeatureFlagCatalog.GetTimeSpan("RgStreamRunner.InferredStdinTimeoutMs");

    internal static bool CanStream(RgOptions opts) =>
        opts.Output.Stream
        && !opts.Output.Json
        && !opts.Output.ListFiles
        && (string.IsNullOrEmpty(opts.Output.Sort) || opts.Output.Sort == "none")
        && (!opts.Output.Offset.HasValue || opts.Output.Offset.Value == 0);
    internal static int StreamSearch(RgQuery query, RgOptions opts, CancellationToken token) {
        var hasOutput = false;
        var fileCount = 0;
        var limit = opts.Output.HeadLimit.HasValue ? opts.Output.HeadLimit.Value : 250;
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        var sb = new StringBuilder(256);
        try {
            RgEngine.Search(query, streamCts.Token, onFileResult: r => {
                var current = Interlocked.Increment(ref fileCount);
                if (limit > 0 && current > limit)
                    return;
                hasOutput = true;
                sb.Clear();
                switch (opts.Output.OutputMode) {
                    case SearchOutputMode.Content:
                        if (r.ContentLines is not null)
                            foreach (var line in r.ContentLines)
                                sb.Append(line).Append('\n');
                        break;
                    case SearchOutputMode.Count:
                        sb.Append(r.FilePath.Replace('\\', '/')).Append(':').Append(r.MatchCount).Append('\n');
                        break;
                    default:
                        sb.Append(r.FilePath.Replace('\\', '/')).Append('\n');
                        break;
                }
                if (sb.Length > 0)
                    Console.Write(sb);
                if (limit > 0 && current == limit)
                    streamCts.Cancel();
            });
        } catch (OperationCanceledException) when (!token.IsCancellationRequested && limit > 0 && Volatile.Read(ref fileCount) >= limit) {
            // head-limit 截断，非超时
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            Console.Error.WriteLine($"搜索超时（{opts.Output.TimeoutSeconds}s）。请缩小搜索范围、用 --type/-g 过滤，或增加 --timeout。");
            return 124;
        }
        if (hasOutput && limit > 0 && Volatile.Read(ref fileCount) >= limit)
            Console.Write($"[pagination: limit: {limit}]\n");
        return hasOutput ? 0 : 1;
    }
    /// <summary>
    /// 读 stdin，超过 <see cref="InferredStdinTimeout"/> 没读到内容就放弃（返回 null）。
    /// <para>为什么需要上限：stdin 若是「打开但永不 EOF」的管道（agent、CI、包装脚本都长这样），
    /// <c>ReadToEnd</c> 会永不返回。而这个 <c>"-"</c> 是程序自己猜出来的（用户没给路径），
    /// 不该让一次猜错变成静默挂死 —— 实测直跑 <c>jcc-rg id:</c> 在死管道上挂 15 秒以上、零输出。</para>
    /// <para>阻塞读放在长驻线程上：Windows 上重定向 stdin 是同步原生 ReadFile，取消令牌打断不了，
    /// 只能等超时后直接放弃这个线程（随进程退出回收）。</para>
    /// </summary>
    internal static async Task<string?> ReadInferredStdinAsync(CancellationToken ct) {
        var reader = Task.Factory.StartNew(
            () => Console.In.ReadToEnd(),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        var finished = await Task.WhenAny(reader, Task.Delay(InferredStdinTimeout, ct)).ConfigureAwait(false);
        if (ReferenceEquals(finished, reader))
            return await reader.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return null;
    }
}
