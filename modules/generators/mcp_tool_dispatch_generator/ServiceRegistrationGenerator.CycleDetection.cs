namespace McpToolDispatch.Generator;

public sealed partial class ServiceRegistrationGenerator {
    /// <summary>
    /// 编译期 DI 重复注册检测：同一类对同一接口多次重复注册时报错。
    /// </summary>
    private static void DetectDuplicateRegistrationsAndReport(SourceProductionContext context, ImmutableArray<ServiceRegistrationInfo> services) {
        foreach (var info in services) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reg in info.Registrations) {
                if (reg.InterfaceName is null) continue;
                if (!seen.Add(reg.InterfaceName)) {
                    var implShortName = info.ImplementationName;
                    var lastDot = implShortName.LastIndexOf('.');
                    if (lastDot >= 0 && lastDot < implShortName.Length - 1)
                        implShortName = implShortName.Substring(lastDot + 1);

                    var ifaceShortName = reg.InterfaceName;
                    lastDot = ifaceShortName.LastIndexOf('.');
                    if (lastDot >= 0 && lastDot < ifaceShortName.Length - 1)
                        ifaceShortName = ifaceShortName.Substring(lastDot + 1);

                    var location = info.Location ?? Location.None;
                    context.ReportDiagnostic(Diagnostic.Create(DiDuplicateRegisterRule, location, implShortName, ifaceShortName));
                }
            }
        }
    }

    /// <summary>
    /// 编译期 DI 循环依赖检测：基于 DFS 三色标记法（白=未访问，灰=正在访问，黑=已完成）。
    /// 构建实现类型间的邻接表（接口依赖映射为实现类型，跳过可选依赖），
    /// 发现灰节点即存在环。环中任一类型标注 [AllowCycle] 则豁免，否则报 Diagnostic。
    /// </summary>
    private static void DetectCyclesAndReport(
        SourceProductionContext context,
        ImmutableArray<ServiceRegistrationInfo> services) {
        // 构建接口→实现映射
        var interfaceToImpl = new Dictionary<string, string>();
        foreach (var svc in services) {
            foreach (var reg in svc.Registrations) {
                if (reg.InterfaceName is not null && reg.InterfaceName != svc.ImplementationName)
                    interfaceToImpl[reg.InterfaceName] = svc.ImplementationName;
            }
        }

        // 所有实现类型集合
        var allImpls = new HashSet<string>(services.Select(s => s.ImplementationName));

        // 构建邻接表：实现类型 → 依赖的实现类型
        var adjacency = new Dictionary<string, List<string>>();
        var locationMap = new Dictionary<string, Location?>();
        var allowCycleSet = new HashSet<string>();

        foreach (var svc in services) {
            var implName = svc.ImplementationName;
            if (!adjacency.ContainsKey(implName))
                adjacency[implName] = new List<string>();
            locationMap[implName] = svc.Location;
            if (svc.HasAllowCycle)
                allowCycleSet.Add(implName);

            foreach (var dep in svc.ConstructorDependencies) {
                if (dep.IsOptional)
                    continue;

                // 将接口依赖替换为实现类型
                var depImpl = dep.DependencyType;
                if (interfaceToImpl.TryGetValue(dep.DependencyType, out var impl))
                    depImpl = impl;

                // 只关注DI服务之间的依赖
                if (allImpls.Contains(depImpl))
                    adjacency[implName].Add(depImpl);
            }
        }

        // DFS三色标记检测环
        var color = new Dictionary<string, int>();
        foreach (var node in adjacency.Keys)
            color[node] = 0;

        var reportedCycles = new HashSet<string>();
        foreach (var node in adjacency.Keys) {
            int nodeColor;
            color.TryGetValue(node, out nodeColor);
            if (nodeColor == 0) {
                var path = new List<string>();
                DfsCycle(node, adjacency, color, path, context, locationMap, allowCycleSet, reportedCycles);
            }
        }
    }

    /// <summary>
    /// DFS 三色标记递归：0=白未访问，1=灰正在访问，2=黑已完成。
    /// 遇到灰节点表示发现环，提取环路径并检查 [AllowCycle] 豁免。
    /// </summary>
    private static void DfsCycle(
        string node,
        Dictionary<string, List<string>> adjacency,
        Dictionary<string, int> color,
        List<string> path,
        SourceProductionContext context,
        Dictionary<string, Location?> locationMap,
        HashSet<string> allowCycleSet,
        HashSet<string> reportedCycles) {
        color[node] = 1; // 灰
        path.Add(node);

        if (adjacency.TryGetValue(node, out var neighbors)) {
            foreach (var neighbor in neighbors) {
                int neighborColor;
                color.TryGetValue(neighbor, out neighborColor);
                if (neighborColor == 1) // 遇到灰节点 = 发现环
                {
                    // 提取环：从path中找到neighbor的位置到当前
                    var cycleStart = path.IndexOf(neighbor);
                    var cycle = path.Skip(cycleStart).ToList();

                    // 检查[AllowCycle]豁免
                    var hasAllowCycle = cycle.Any(n => allowCycleSet.Contains(n));
                    if (!hasAllowCycle) {
                        // 去重
                        var normalized = NormalizeCycleKey(cycle);
                        if (reportedCycles.Add(normalized)) {
                            var cycleStr = string.Join(" → ", cycle) + " → " + cycle[0];
                            var location = cycle.Select(n => locationMap[n]).FirstOrDefault(l => l is not null) ?? Location.None;
                            context.ReportDiagnostic(Diagnostic.Create(DiCycleRule, location, cycleStr));
                        }
                    }
                } else if (neighborColor == 0) // 白节点，继续DFS
                  {
                    DfsCycle(neighbor, adjacency, color, path, context, locationMap, allowCycleSet, reportedCycles);
                }
            }
        }

        path.RemoveAt(path.Count - 1);
        color[node] = 2; // 黑
    }

    /// <summary>
    /// 环路径规范化：将环旋转到最小元素开头，用于去重（同一环不同起点只报一次）。
    /// </summary>
    private static string NormalizeCycleKey(List<string> cycle) {
        var minIdx = 0;
        for (var i = 1; i < cycle.Count; i++) {
            if (string.CompareOrdinal(cycle[i], cycle[minIdx]) < 0)
                minIdx = i;
        }
        var rotated = new string[cycle.Count];
        for (var i = 0; i < cycle.Count; i++)
            rotated[i] = cycle[(minIdx + i) % cycle.Count];
        return string.Join("->", rotated);
    }
}
