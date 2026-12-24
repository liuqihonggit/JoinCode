namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 节点服务解析器 — 将 (consumerId, nodeId) 组合映射到 DI 容器中的服务实例
/// 同一节点ID在不同消费点中可能对应不同的泛型实例（如 CrashSnapshotMiddleware&lt;TContext&gt;）
/// 因此使用 consumerId + nodeId 组合 key 确保正确解析
/// </summary>
public sealed class NodeServiceResolver {
    private readonly FrozenDictionary<string, Func<IServiceProvider, object>> _factories;

    /// <summary>已在建表时报告过的注入目标 — 多个管线共用同一目标时只报一行，不刷屏。</summary>
    private static readonly ConcurrentDictionary<string, byte> ReportedFaultTargets = new(StringComparer.Ordinal);

    private NodeServiceResolver(FrozenDictionary<string, Func<IServiceProvider, object>> factories) {
        _factories = factories;
    }

    /// <summary>从工厂映射表构建解析器</summary>
    public static NodeServiceResolver Build(IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> factories) {
        var map = factories.ToFrozenDictionary(StringComparer.Ordinal);
        ReportFaultTargetIfMissing(map.Keys);
        return new NodeServiceResolver(map);
    }

    /// <summary>
    /// 构建解析器：<paramref name="overrides"/> 优先，<paramref name="fallback"/> 只补缺。
    /// <para>
    /// TASK100 S8（§24.2 / §24.3）：运行期过去只吃「手写清单」，而 <c>--dump-nodes</c> 与门禁吃
    /// 「编译期 catalog」—— 两份真相。新增 <c>[NodeFactory]</c> 却忘了改手写清单时，
    /// 门禁全绿而运行期静默跳过该中间件（安全域表现为「少一道守卫」）。
    /// </para>
    /// <para>
    /// 合并规则必须是「手写优先」而不是「catalog 替换」：22 条参数化工厂
    /// （<c>CreateCrashSnapshot</c> / <c>CreateRateLimit</c> / <c>CreateRetry</c> …）在 catalog 侧
    /// 只会生成 <c>GetRequiredService&lt;T&gt;()</c>，会丢掉 consumer 名与限流/重试参数（§24.3）。
    /// 覆盖层保持原行为，catalog 只负责兜底新增节点。
    /// </para>
    /// </summary>
    /// <param name="overrides">优先来源（手写 / 参数化工厂）。</param>
    /// <param name="fallback">兜底来源（编译期 catalog）。</param>
    public static NodeServiceResolver BuildWithFallback(
        IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> overrides,
        IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> fallback) {
        var merged = new Dictionary<string, Func<IServiceProvider, object>>(StringComparer.Ordinal);
        foreach (var kv in overrides) merged[kv.Key] = kv.Value;
        foreach (var kv in fallback) {
            if (!merged.ContainsKey(kv.Key)) merged[kv.Key] = kv.Value;
        }
        var map = merged.ToFrozenDictionary(StringComparer.Ordinal);
        ReportFaultTargetIfMissing(map.Keys);
        return new NodeServiceResolver(map);
    }

    /// <summary>
    /// 编译期确定的工厂 catalog（G5 节点自动归纳的唯一数据源，只读暴露）。
    /// 与 <c>NodeRegistry.BuildFromCatalog</c> 共用同一份，不另生成第二套节点清单。
    /// </summary>
    public IReadOnlyDictionary<string, Func<IServiceProvider, object>> Factories => _factories;

    /// <summary>按 consumerId + nodeId 尝试解析服务实例</summary>
    public bool TryResolve(string consumerId, NodeId nodeId, IServiceProvider sp, [NotNullWhen(true)] out object? service) {
        var key = CombineKey(consumerId, nodeId);
        // TASK164 §5.4 D3 测试接缝：零件级故障注入的唯一调用点。
        // 放在解析入口而不是各中间件内部 —— 一处断言即可证明「装配失败不会带病继续」。
        // JCC_FAULT_AT 未设置时 FaultInjection 只做一次静态布尔判断，零开销、零分配。
        JoinCode.Abstractions.Parts.FaultInjection.ThrowIfTargeted(key);
        if (_factories.TryGetValue(key, out var factory)) {
            service = factory(sp);
            return true;
        }
        service = null;
        return false;
    }

    /// <summary>
    /// 建表时校验故障注入目标是否存在于工厂表；不存在就列出最相似的候选。
    /// <para>
    /// 为什么不在 <see cref="TryResolve"/> 里判断：拼错的幽灵目标从不参与真实解析，
    /// 解析入口永远只会看到合法 key，那条路径上永远不可能发现「目标写错了」。
    /// 只有建表时手上有全集，才谈得上给候选。
    /// </para>
    /// </summary>
    /// <param name="keys">当前工厂表的全部组合键。</param>
    private static void ReportFaultTargetIfMissing(ICollection<string> keys) {
        if (!JoinCode.Abstractions.Parts.FaultInjection.TryGetTarget(out var target)) return;
        foreach (var key in keys) {
            if (string.Equals(key, target, StringComparison.Ordinal)) return;
        }
        if (!ReportedFaultTargets.TryAdd(target, 0)) return;

        var candidates = SuggestKeys(target, keys);
        var hint = candidates.Count == 0 ? "（无可推荐候选）" : string.Join(", ", candidates);
        Diag.WriteLine($"[FAULT] 故障注入目标 '{target}' 不在当前工厂表（{keys.Count} 个键）；最相似候选: {hint}");
    }

    /// <summary>
    /// 为拼错的组合键找候选：先在同一消费点内找节点名互相包含的，再退化为找最相似的消费点前缀。
    /// </summary>
    /// <param name="key">拼错的组合键。</param>
    /// <param name="keys">当前工厂表的全部组合键。</param>
    /// <returns>最多 3 个候选键。</returns>
    private static List<string> SuggestKeys(string key, IEnumerable<string> keys) {
        const int MaxSuggestions = 3;
        var suggestions = new List<string>(MaxSuggestions);
        var separator = key.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0) return suggestions;

        var consumer = key[..separator];
        var node = key[(separator + 1)..];
        var consumerPrefix = consumer + ":";

        foreach (var candidate in keys) {
            if (!candidate.StartsWith(consumerPrefix, StringComparison.Ordinal)) continue;
            var candidateNode = candidate[consumerPrefix.Length..];
            if (candidateNode.Contains(node, StringComparison.OrdinalIgnoreCase)
                || node.Contains(candidateNode, StringComparison.OrdinalIgnoreCase)) {
                suggestions.Add(candidate);
                if (suggestions.Count >= MaxSuggestions) return suggestions;
            }
        }

        if (suggestions.Count > 0) return suggestions;

        // 消费点名本身也可能拼错：按前缀包含关系找最像的消费点，取它的首个节点做示例。
        foreach (var candidate in keys) {
            var candidateSeparator = candidate.IndexOf(':', StringComparison.Ordinal);
            if (candidateSeparator <= 0) continue;
            var candidateConsumer = candidate[..candidateSeparator];
            if (candidateConsumer.Contains(consumer, StringComparison.OrdinalIgnoreCase)
                || consumer.Contains(candidateConsumer, StringComparison.OrdinalIgnoreCase)) {
                suggestions.Add(candidate);
                if (suggestions.Count >= MaxSuggestions) return suggestions;
            }
        }
        return suggestions;
    }

    /// <summary>按 consumerId + nodeId 尝试解析服务实例（类型安全版本）</summary>
    public bool TryResolve<T>(string consumerId, NodeId nodeId, IServiceProvider sp, [NotNullWhen(true)] out T? service) where T : class {
        if (TryResolve(consumerId, nodeId, sp, out var raw) && raw is T typed) {
            service = typed;
            return true;
        }
        service = null;
        return false;
    }

    /// <summary>组合 key 格式：consumerId + ":" + nodeId</summary>
    public static string CombineKey(string consumerId, NodeId nodeId) {
        if (consumerId.Contains(':') || nodeId.Value.Contains(':'))
            throw new ArgumentException($"consumerId and nodeId must not contain ':' — got consumerId='{consumerId}', nodeId='{nodeId.Value}'");
        return $"{consumerId}:{nodeId.Value}";
    }
}
