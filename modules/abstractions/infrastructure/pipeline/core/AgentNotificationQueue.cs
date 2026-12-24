namespace Infrastructure.Pipeline;

/// <summary>
/// 代理通知队列实现 — 子代理完成后入队通知，主代理或父代理出队消费。
/// <para>
/// DSG058：队列是"事件流 + 出队压实"。入队永远追加（无锁，只依赖 <see cref="ConcurrentQueue{T}"/>）；
/// 出队时按通知身份做一次结构压实：同键已有事实 → 丢弃全部断言；否则同键断言只留优先级最高的一条。
/// 这样"告警后又在同一轮完成"只会投递完成一条，token 与判断都不浪费。
/// </para>
/// </summary>
public sealed partial class AgentNotificationQueue : ServiceEntity, JoinCode.Abstractions.Interfaces.IAgentNotificationQueue {
    private const string MainBucketKey = "\0main";

    private readonly ConcurrentDictionary<string, ConcurrentQueue<JoinCode.Abstractions.Interfaces.QueuedNotification>> _buckets =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<AgentNotificationQueue>? _logger;

    /// <summary>
    /// 构造函数 — 注入可选日志记录器
    /// </summary>
    /// <param name="logger">日志记录器，可为 null</param>
    public AgentNotificationQueue(ILogger<AgentNotificationQueue>? logger = null) {
        _logger = logger;
    }

    /// <inheritdoc/>
    public void Enqueue(AgentId? parentAgentId, string notificationXml) =>
        EnqueueNotice(parentAgentId, notificationXml, key: null, JoinCode.Abstractions.Interfaces.NoticeKind.Fact);

    /// <inheritdoc/>
    public void EnqueueNotice(
        AgentId? parentAgentId, string notificationXml, string? key,
        JoinCode.Abstractions.Interfaces.NoticeKind kind, string? handle = null) {
        var notification = new JoinCode.Abstractions.Interfaces.QueuedNotification {
            Xml = notificationXml,
            TargetAgentId = parentAgentId,
            Key = key,
            Kind = kind,
            Handle = handle,
        };

        GetBucket(parentAgentId?.Value).Enqueue(notification);
        _logger?.LogDebug("[AgentNotificationQueue] 入队通知: TargetAgentId={AgentId}, Kind={Kind}, Key={Key}, Length={Len}",
            parentAgentId?.Value ?? "(main)", kind, key ?? "-", notificationXml.Length);
        Diag.WriteLine($"[NOTIFY-QUEUE] enqueue target={parentAgentId?.Value ?? "(main)"} kind={kind} key={key ?? "-"} len={notificationXml.Length}");
    }

    /// <inheritdoc/>
    public IReadOnlyList<JoinCode.Abstractions.Interfaces.QueuedNotification> DequeueAll(AgentId? currentAgentId = null) {
        var drained = new List<JoinCode.Abstractions.Interfaces.QueuedNotification>();

        if (currentAgentId is null) {
            // 主线程是顶层消费者：排空所有目标桶（保持旧行为，主代理能看到所有后台完成通知）
            foreach (var bucket in _buckets.Values)
                DrainBucket(bucket, drained);
        } else {
            // 子代理只消费「广播桶 + 自己的桶」，绝不碰其他代理的桶（TASK105 D7）
            DrainExistingBucket(MainBucketKey, drained);
            DrainExistingBucket(currentAgentId.Value.Value, drained);
        }

        var results = Compact(drained);
        if (results.Count > 0) {
            _logger?.LogDebug("[AgentNotificationQueue] 出队 {Count} 条通知 (currentAgentId={AgentId})",
                results.Count, currentAgentId?.Value ?? "(main)");
        }
        return results;
    }

    /// <inheritdoc/>
    public bool HasPendingNotifications => _buckets.Values.Any(static bucket => !bucket.IsEmpty);

    /// <inheritdoc/>
    public int PendingCount => _buckets.Values.Sum(static bucket => bucket.Count);

    /// <summary>
    /// 出队压实 — 事实作废同键断言；无事实时同键断言只留优先级最高（同级留最早一条，保住已等时长）。
    /// </summary>
    private static List<JoinCode.Abstractions.Interfaces.QueuedNotification> Compact(
        List<JoinCode.Abstractions.Interfaces.QueuedNotification> items) {
        if (items.Count < 2)
            return items;

        var factKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items) {
            if (item.Kind == JoinCode.Abstractions.Interfaces.NoticeKind.Fact && item.Key is { Length: > 0 } key)
                factKeys.Add(key);
        }

        var keep = new bool[items.Count];
        var bestAssertion = new Dictionary<string, int>(StringComparer.Ordinal);
        var superseded = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < items.Count; i++) {
            var item = items[i];
            if (item.Key is not { Length: > 0 }) {
                keep[i] = true;
                continue;
            }
            if (item.Kind == JoinCode.Abstractions.Interfaces.NoticeKind.Fact) {
                keep[i] = true;
                continue;
            }
            if (factKeys.Contains(item.Key)) {
                superseded[item.Key] = superseded.GetValueOrDefault(item.Key) + 1;
                continue;
            }
            if (!bestAssertion.TryGetValue(item.Key, out var best)) {
                bestAssertion[item.Key] = i;
                keep[i] = true;
                continue;
            }
            if (item.Kind > items[best].Kind) {
                keep[best] = false;
                superseded[item.Key] = superseded.GetValueOrDefault(item.Key) + 1;
                bestAssertion[item.Key] = i;
                keep[i] = true;
                continue;
            }
            superseded[item.Key] = superseded.GetValueOrDefault(item.Key) + 1;
        }

        foreach (var (key, count) in superseded)
            Diag.WriteLine($"[NOTIFY-COMPACT] drain drop key={key} count={count}");

        var result = new List<JoinCode.Abstractions.Interfaces.QueuedNotification>(items.Count);
        for (var i = 0; i < items.Count; i++) {
            if (!keep[i])
                continue;
            var item = items[i];
            // 幸存者带上"本键被压掉几条"，供调用方观测；事实与断言都适用。
            if (item.Key is { Length: > 0 } key && superseded.TryGetValue(key, out var dropped))
                item = item with { Superseded = dropped };
            result.Add(item);
        }
        return result;
    }

    private ConcurrentQueue<JoinCode.Abstractions.Interfaces.QueuedNotification> GetBucket(string? agentId) =>
        _buckets.GetOrAdd(agentId ?? MainBucketKey,
            static _ => new ConcurrentQueue<JoinCode.Abstractions.Interfaces.QueuedNotification>());

    /// <summary>
    /// 只排空指定目标的桶，绝不遍历其他代理的桶 —— 否则会把别的代理的通知丢掉
    /// （TASK105 D7；旧实现 while TryDequeue 全队列 + 过滤即丢弃）。
    /// </summary>
    private void DrainExistingBucket(string bucketKey, List<JoinCode.Abstractions.Interfaces.QueuedNotification> results) {
        if (!_buckets.TryGetValue(bucketKey, out var bucket))
            return;

        DrainBucket(bucket, results);
    }

    private static void DrainBucket(
        ConcurrentQueue<JoinCode.Abstractions.Interfaces.QueuedNotification> bucket,
        List<JoinCode.Abstractions.Interfaces.QueuedNotification> results) {
        while (bucket.TryDequeue(out var notification))
            results.Add(notification);
    }

    /// <summary>
    /// 释放资源，清空通知队列
    /// </summary>
    public override void Dispose() {
        foreach (var bucket in _buckets.Values) {
            while (bucket.TryDequeue(out _)) { }
        }
        _buckets.Clear();
        base.Dispose();
    }
}
