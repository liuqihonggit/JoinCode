namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 插件依赖图 — 动态拓扑解析(ADR 0098)
/// <para>记录"插件→依赖的服务类型"声明,卸载时通过 providerResolver 动态解析当前提供者</para>
/// <para>服务热替换(A 卸载后 C 重新 Provide)自动生效,无需快照</para>
/// <para>线程安全由 Actor 串行保证,内部无锁</para>
/// </summary>
public sealed class PluginDependencyGraph {
    private readonly Dictionary<string, HashSet<Type>> _declarations = new();
    private readonly Dictionary<string, HashSet<string>> _pluginDependencies = new();

    /// <summary>声明插件依赖某服务类型</summary>
    public void DeclareServiceDependency(string plugin, Type serviceType) {
        if (!_declarations.TryGetValue(plugin, out var set))
            _declarations[plugin] = set = new();
        set.Add(serviceType);
    }

    /// <summary>
    /// 声明插件依赖另一个插件(插件名级依赖,ADR 0098 维度11整合)
    /// <para>替代 FindDependentPlugins 的静态遍历,支持拓扑排序</para>
    /// </summary>
    public void DeclarePluginDependency(string plugin, string dependsOn) {
        if (!_pluginDependencies.TryGetValue(dependsOn, out var set))
            _pluginDependencies[dependsOn] = set = new();
        set.Add(plugin);
    }

    /// <summary>移除插件的所有声明 — 卸载后清理</summary>
    public void RemovePlugin(string id) {
        _declarations.Remove(id);
        _pluginDependencies.Remove(id);
        foreach (var kv in _pluginDependencies)
            kv.Value.Remove(id);
    }

    /// <summary>获取直接依赖指定插件的所有插件(插件名级)</summary>
    public IReadOnlyList<string> GetDependents(string plugin) =>
        _pluginDependencies.TryGetValue(plugin, out var set) ? set.ToList() : Array.Empty<string>();

    /// <summary>
    /// 根据当前服务注册表动态解析拓扑卸载顺序
    /// </summary>
    /// <param name="root">起始卸载插件</param>
    /// <param name="providerResolver">服务类型 → 当前提供者插件 id 或 null</param>
    /// <returns>拓扑卸载顺序(依赖者先,被依赖者后)</returns>
    public IReadOnlyList<string> GetUnloadOrder(string root, Func<Type, string?> providerResolver) {
        var dependents = BuildDependentsMap(providerResolver);
        var order = new List<string>();
        var visited = new HashSet<string>();
        var stack = new Stack<(string Node, bool Expanded)>();
        stack.Push((root, false));

        while (stack.Count > 0) {
            var (node, expanded) = stack.Pop();
            if (expanded) {
                order.Add(node);
                continue;
            }
            if (!visited.Add(node)) continue;

            stack.Push((node, true));
            if (!dependents.TryGetValue(node, out var ds)) continue;
            var children = ds.ToList();
            for (var i = children.Count - 1; i >= 0; i--) {
                stack.Push((children[i], false));
            }
        }
        return order;
    }

    /// <summary>描述当前依赖关系(用于诊断)</summary>
    public string Describe(Func<Type, string?> providerResolver) {
        var dependents = BuildDependentsMap(providerResolver);
        var lines = new List<string>();
        foreach (var (provider, ds) in dependents)
            foreach (var d in ds)
                lines.Add($"  {provider} 被 [{d}] 依赖");
        return lines.Count == 0 ? "  (空)" : string.Join(Environment.NewLine, lines);
    }

    private Dictionary<string, HashSet<string>> BuildDependentsMap(Func<Type, string?> providerResolver) {
        var dependents = new Dictionary<string, HashSet<string>>();
        foreach (var (plugin, types) in _declarations) {
            foreach (var t in types) {
                var provider = providerResolver(t);
                if (provider == null) continue;
                if (!dependents.TryGetValue(provider, out var ds))
                    dependents[provider] = ds = new();
                ds.Add(plugin);
            }
        }
        return dependents;
    }
}