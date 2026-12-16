namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// Profile 继承链解析器 — "省略即继承"合并器
/// 参考 Harness² Tree dict 模式：子 Profile 只声明差异，未提及的从父 Profile 继承
/// 合并顺序：排除 → 新增 → 覆写
/// </summary>
public sealed class NodeProfileResolver {
    private static readonly int MaxInheritanceDepth = FeatureFlagCatalog.GetInt("NodeProfileResolver.MaxInheritanceDepth"); // yaml默认 3
    private readonly FrozenDictionary<string, NodeProfile> _profiles;
    private readonly ILogger<NodeProfileResolver>? _logger;

    /// <summary>可用 Profile 名称列表</summary>
    public IReadOnlyList<string> AvailableProfiles => _profiles.Keys.Order().ToArray();

    /// <summary>从已加载的 Profile 字典构建解析器</summary>
    public NodeProfileResolver(FrozenDictionary<string, NodeProfile> profiles, ILogger<NodeProfileResolver>? logger = null) {
        _profiles = profiles;
        _logger = logger;
    }

    /// <summary>解析指定 Profile 的完整继承链，返回合并后的 ResolvedProfile</summary>
    public ResolvedProfile Resolve(string profileName) {
        var resolved = Resolve(profileName, [], 0);
        ValidateNoDuplicates(resolved);
        return resolved;
    }

    /// <summary>
    /// 把节点列表建成 id 索引，并在建索引时点名重复项。
    /// <para>
    /// 原先直接 <c>ToDictionary(n =&gt; n.Id)</c>：重复 id 会抛 <see cref="ArgumentException"/>，
    /// 消息只有 <c>Key: anthropic</c> —— 5 个消费点里哪个重复、该怎么改，全靠猜。
    /// 这里改成显式校验，错误里带完整 <c>consumer:node</c> 与处置提示。
    /// </para>
    /// </summary>
    /// <param name="consumerId">消费点名。</param>
    /// <param name="nodes">节点列表。</param>
    /// <returns>id → 节点 的索引。</returns>
    /// <exception cref="InvalidOperationException">同一消费点内出现重复节点 ID。</exception>
    private static Dictionary<string, ResolvedNodeEntry> IndexNodes(string consumerId, IReadOnlyList<ResolvedNodeEntry> nodes) {
        var index = new Dictionary<string, ResolvedNodeEntry>(nodes.Count, StringComparer.Ordinal);
        foreach (var node in nodes) {
            if (!index.TryAdd(node.Id, node)) {
                throw new InvalidOperationException(
                    $"[COMPOSE] 消费点 '{consumerId}' 内节点 '{node.Id}' 重复声明（{consumerId}:{node.Id}）。" +
                    "互斥消费点内同一节点只能出现一次；要调整优先级或配置请用 overrides，不要重复列出。");
            }
        }
        return index;
    }

    /// <summary>
    /// 校验解析结果里每个消费点都没有重复节点（根 profile 与继承链共用）。
    /// </summary>
    /// <param name="profile">解析结果。</param>
    /// <exception cref="InvalidOperationException">任一共消费点内出现重复节点 ID。</exception>
    private static void ValidateNoDuplicates(ResolvedProfile profile) {
        foreach (var (consumerId, consumer) in profile.Consumers) {
            if (consumer.Nodes.Count <= 1) continue;
            _ = IndexNodes(consumerId, consumer.Nodes);
        }
    }

    private ResolvedProfile Resolve(string profileName, HashSet<string> visited, int depth) {
        var chain = new List<NodeProfile>();
        var chainNames = new HashSet<string>(StringComparer.Ordinal);
        var currentName = profileName;
        var currentDepth = depth;

        while (true) {
            if (!_profiles.TryGetValue(currentName, out var profile))
                throw new ArgumentException($"Profile '{currentName}' 不存在。可用 Profile: {string.Join(", ", _profiles.Keys.Order())}");

            if (currentDepth > MaxInheritanceDepth)
                throw new InvalidOperationException($"Profile '{currentName}' 继承链超过最大深度 {MaxInheritanceDepth}");

            if (profile.Inherits is null) {
                chain.Add(profile);
                break;
            }

            if (visited.Contains(currentName) || chainNames.Contains(currentName)) {
                var path = visited.Concat(chainNames).Append(currentName);
                throw new InvalidOperationException($"Profile 继承成环: '{currentName}' 已出现在链中 [{string.Join(" → ", path)}]");
            }

            chainNames.Add(currentName);
            chain.Add(profile);
            currentName = profile.Inherits;
            currentDepth++;
        }

        var resolved = ResolveSelf(chain[^1]);
        for (var i = chain.Count - 2; i >= 0; i--) {
            resolved = Merge(resolved, chain[i]);
        }

        foreach (var name in chainNames) visited.Remove(name);
        return resolved;
    }

    private ResolvedProfile ResolveSelf(NodeProfile profile) {
        var consumers = new Dictionary<string, ResolvedConsumerConfig>(StringComparer.Ordinal);
        foreach (var (consumerId, config) in profile.Consumers) {
            var nodes = config.Nodes
                .Select(n => new ResolvedNodeEntry(n.Id, n.Priority, n.EnabledWhenFeatureFlag, n.Config))
                .ToArray();
            consumers[consumerId] = new ResolvedConsumerConfig(consumerId, nodes, config.Contract ?? NodeContract.Middleware);
        }

        // 根 profile（无 inherits）同样要应用 excludes：否则 base.yaml 里写的排除项会被静默丢掉
        // —— 没有警告、没有报错，节点照旧在，排查时只能怀疑人生。
        ApplyExcludes(profile, consumers);
        var resolved = new ResolvedProfile(profile.Name, consumers.ToFrozenDictionary(StringComparer.Ordinal));
        ValidateNoDuplicates(resolved);
        return resolved;
    }

    /// <summary>
    /// 解析一条 excludes 条目：<c>consumer:node</c> → (consumer, node)；<c>node</c> → (null, node)。
    /// <para>
    /// 判定「前缀是否真是消费点」而不是「是否含冒号」：节点 ID 的全局命名空间里没有禁止冒号的规则，
    /// 直接按冒号劈开会把一个合法节点 ID 拆成两半，且错误形态是**静默少一个节点**（不是报错），
    /// 排查成本极高。用父级已有的消费点做白名单，误判方向就变成无害的「整串当节点 ID」。
    /// </para>
    /// </summary>
    /// <param name="entry">excludes 中的一条原文。</param>
    /// <param name="consumers">合并中的消费点集合（父级已解析结果）。</param>
    /// <returns>消费点限定符（无则 null）与实际节点 ID。</returns>
    private static (string? Consumer, string Node) SplitExclude(string entry, IReadOnlyDictionary<string, ResolvedConsumerConfig> consumers) {
        var separator = entry.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0) return (null, entry);

        var prefix = entry[..separator];
        return consumers.ContainsKey(prefix) ? (prefix, entry[(separator + 1)..]) : (null, entry);
    }

    /// <summary>
    /// 应用一条 profile 的 excludes —— 根 profile 与继承链子 profile 共用同一段逻辑。
    /// <para>两种写法：</para>
    /// <list type="bullet">
    /// <item><c>node</c> — 从所有消费点移除（历史语义，<c>crash-snapshot-mw</c> 这类「全环境关掉」用它）</item>
    /// <item><c>consumer:node</c> — 只从指定消费点移除（TASK100 S7）</item>
    /// </list>
    /// <para>为什么需要后者：节点 ID 是全局命名空间，工具组 <c>web</c> 与将来任何名为 web 的中间件会互相误伤。
    /// 前缀只有在「确实是已存在的消费点」时才当限定符 —— 否则整串仍按节点 ID 处理。</para>
    /// </summary>
    /// <param name="profile">声明了 excludes 的 profile。</param>
    /// <param name="consumers">正在合并的消费点集合（就地修改）。</param>
    private void ApplyExcludes(NodeProfile profile, Dictionary<string, ResolvedConsumerConfig> consumers) {
        foreach (var entry in profile.Excludes) {
            var (scopedConsumer, nodeId) = SplitExclude(entry, consumers);
            var foundAny = false;
            foreach (var (consumerId, consumerConfig) in consumers) {
                if (scopedConsumer is not null && consumerId != scopedConsumer) continue;
                if (consumerConfig.Nodes.Any(n => n.Id == nodeId)) {
                    foundAny = true;
                    var filtered = consumerConfig.Nodes.Where(n => n.Id != nodeId).ToArray();
                    consumers[consumerId] = consumerConfig with { Nodes = filtered };
                }
            }

            if (foundAny) continue;

            if (scopedConsumer is null)
                _logger?.LogWarning("Profile '{ProfileName}' excludes node '{NodeId}' but it was not found in any consumer", profile.Name, nodeId);
            else
                _logger?.LogWarning("Profile '{ProfileName}' excludes node '{NodeId}' from consumer '{ConsumerId}' but it was not found there", profile.Name, nodeId, scopedConsumer);
        }
    }

    private static FrozenDictionary<string, string> MergeConfig(IReadOnlyDictionary<string, string> baseConfig, IReadOnlyDictionary<string, string> overrideConfig) {
        var merged = new Dictionary<string, string>(baseConfig, StringComparer.Ordinal);
        foreach (var (key, value) in overrideConfig)
            merged[key] = value;
        return merged.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private ResolvedProfile Merge(ResolvedProfile parent, NodeProfile child) {
        var consumers = new Dictionary<string, ResolvedConsumerConfig>(parent.Consumers, StringComparer.Ordinal);

        // 1. 排除子 Profile 明确移除的节点
        ApplyExcludes(child, consumers);

        // 2. 添加子 Profile 明确新增的消费点或节点
        ApplyIncludes(child, consumers);

        // 3. 覆写子 Profile 明确修改的节点属性
        ApplyOverrides(child, consumers);

        return new ResolvedProfile(child.Name, consumers.ToFrozenDictionary(StringComparer.Ordinal));
    }

    private void ApplyIncludes(NodeProfile child, Dictionary<string, ResolvedConsumerConfig> consumers) {
        foreach (var (consumerId, config) in child.Includes) {
            if (consumers.TryGetValue(consumerId, out var existing)) {
                var existingNodes = IndexNodes(consumerId, existing.Nodes);
                foreach (var newNode in config.Nodes) {
                    var resolved = new ResolvedNodeEntry(newNode.Id, newNode.Priority, newNode.EnabledWhenFeatureFlag, newNode.Config ?? FrozenDictionary<string, string>.Empty);
                    if (existingNodes.TryGetValue(newNode.Id, out var existingNode)) {
                        var mergedConfig = newNode.Config is not null && newNode.Config.Count > 0
                            ? MergeConfig(existingNode.Config, newNode.Config)
                            : existingNode.Config;
                        existingNodes[newNode.Id] = existingNode with {
                            Priority = newNode.Priority != 0 ? newNode.Priority : existingNode.Priority,
                            Config = mergedConfig
                        };
                    } else {
                        existingNodes[newNode.Id] = resolved;
                    }
                }
                // 契约随「省略即继承」：子 Profile 未声明则沿用父级契约。
                consumers[consumerId] = existing with {
                    Nodes = existingNodes.Values.OrderBy(n => n.Priority).ToArray(),
                    Contract = config.Contract ?? existing.Contract
                };
            } else {
                var nodes = config.Nodes
                    .Select(n => new ResolvedNodeEntry(n.Id, n.Priority, n.EnabledWhenFeatureFlag, n.Config))
                    .ToArray();
                consumers[consumerId] = new ResolvedConsumerConfig(consumerId, nodes, config.Contract ?? NodeContract.Middleware);
            }
        }
    }

    private static void ApplyOverrides(NodeProfile child, Dictionary<string, ResolvedConsumerConfig> consumers) {
        foreach (var overrideEntry in child.Overrides) {
            if (consumers.TryGetValue(overrideEntry.Consumer, out var consumerConfig)) {
                var found = false;
                var nodes = consumerConfig.Nodes.Select(n => {
                    if (n.Id != overrideEntry.Node) return n;
                    found = true;
                    var mergedConfig = overrideEntry.Config is not null
                        ? MergeConfig(n.Config, overrideEntry.Config)
                        : n.Config;
                    return n with {
                        Priority = overrideEntry.Priority ?? n.Priority,
                        Config = mergedConfig
                    };
                }).ToArray();
                if (!found)
                    throw new InvalidOperationException($"Override references non-existent node '{overrideEntry.Node}' in consumer '{overrideEntry.Consumer}' of profile '{child.Name}'");
                consumers[overrideEntry.Consumer] = consumerConfig with { Nodes = nodes };
            } else {
                throw new InvalidOperationException($"Override references non-existent consumer '{overrideEntry.Consumer}' in profile '{child.Name}'");
            }
        }
    }
}
