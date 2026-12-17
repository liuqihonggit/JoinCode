namespace JoinCode.CodeIndex.Analytics;

/// <summary>
/// 图可视化实现 — 导出为 DOT(Graphviz) 和 HTML(D3.js 力导向图)
/// </summary>
public sealed class GraphVisualization : ServiceEntity, IGraphVisualization {
    private readonly InMemoryIndexStore _store;

    /// <summary>
    /// 构造图可视化器
    /// </summary>
    /// <param name="store">内存索引存储</param>
    public GraphVisualization(InMemoryIndexStore store) {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>
    /// 导出调用图为 DOT（Graphviz）格式
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>DOT 格式字符串</returns>
    public Task<string> ExportDotAsync(CancellationToken ct) {
        var snap = _store.GetSnapshot();
        return Task.FromResult(BuildDot(snap.CallEdges, "CallGraph"));
    }

    /// <summary>
    /// 导出调用图为 HTML（D3.js 力导向图）格式
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>HTML 格式字符串</returns>
    public Task<string> ExportHtmlAsync(CancellationToken ct) {
        var snap = _store.GetSnapshot();
        return Task.FromResult(BuildHtml(snap.CallEdges));
    }

    /// <summary>
    /// 导出以指定符号为中心的子图为 DOT 格式 — 按跳数 BFS 扩展
    /// </summary>
    /// <param name="centerSymbol">中心符号完全限定名</param>
    /// <param name="hops">BFS 跳数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>DOT 格式字符串</returns>
    public Task<string> ExportSubgraphDotAsync(string centerSymbol, int hops, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(centerSymbol);
        var snap = _store.GetSnapshot();

        var nodes = new HashSet<string>(StringComparer.Ordinal) { centerSymbol };
        var edges = new List<CallEdge>();
        var frontier = new HashSet<string>(StringComparer.Ordinal) { centerSymbol };

        for (var i = 0; i < hops && frontier.Count > 0; i++) {
            var nextFrontier = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sym in frontier) {
                if (snap.CallsByCaller.TryGetValue(sym, out var callees))
                    foreach (var e in callees) {
                        edges.Add(e);
                        if (nodes.Add(e.CalleeSymbol)) nextFrontier.Add(e.CalleeSymbol);
                    }
                if (snap.CallsByCallee.TryGetValue(sym, out var callers))
                    foreach (var e in callers) {
                        edges.Add(e);
                        if (nodes.Add(e.CallerSymbol)) nextFrontier.Add(e.CallerSymbol);
                    }
            }
            frontier = nextFrontier;
        }

        return Task.FromResult(BuildDot(edges, $"Subgraph_{centerSymbol}"));
    }

    /// <summary>
    /// 导出代码架构 Wiki — 包含社区检测、符号分组、依赖关系
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>Markdown Wiki 格式字符串</returns>
    public Task<string> ExportWikiAsync(CancellationToken ct) {
        var snap = _store.GetSnapshot();
        return Task.FromResult(BuildWiki(snap));
    }

    private static string BuildDot(IReadOnlyList<CallEdge> edges, string title) {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"digraph \"{title}\" {{");
        sb.AppendLine("  rankdir=TB;");
        sb.AppendLine("  node [shape=box,fontname=\"Consolas\"];");
        sb.AppendLine();

        var nodeIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var id = 0;
        foreach (var edge in edges) {
            if (!nodeIds.ContainsKey(edge.CallerSymbol))
                nodeIds[edge.CallerSymbol] = $"n{id++}";
            if (!nodeIds.ContainsKey(edge.CalleeSymbol))
                nodeIds[edge.CalleeSymbol] = $"n{id++}";
        }

        foreach (var kvp in nodeIds)
            sb.AppendLine($"  {kvp.Value} [label=\"{EscapeDot(kvp.Key)}\"];");

        sb.AppendLine();
        foreach (var edge in edges) {
            var from = nodeIds[edge.CallerSymbol];
            var to = nodeIds[edge.CalleeSymbol];
            sb.AppendLine($"  {from} -> {to} [label=\"{edge.CallKind}\"];");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string BuildHtml(IReadOnlyList<CallEdge> edges) {
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in edges) { nodes.Add(e.CallerSymbol); nodes.Add(e.CalleeSymbol); }

        var data = new D3GraphDataDto(
            [.. nodes.Select(n => new D3NodeDto(n, 1))],
            [.. edges.Select(e => new D3LinkDto(e.CallerSymbol, e.CalleeSymbol))]
        );
        var json = JsonSerializer.Serialize(data, GraphVizJsonContext.Default.D3GraphDataDto);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html><head><meta charset=\"utf-8\"><title>Call Graph</title>");
        sb.AppendLine("<style>body{margin:0;font-family:Consolas,monospace;} svg{width:100%;height:100vh;}</style>");
        sb.AppendLine("<script src=\"https://d3js.org/d3.v7.min.js\"></script>");
        sb.AppendLine("</head><body><script>");
        sb.AppendLine($"const data={json};");
        sb.AppendLine("const w=window.innerWidth,h=window.innerHeight;");
        sb.AppendLine("const svg=d3.select('body').append('svg').attr('width',w).attr('height',h);");
        sb.AppendLine("const sim=d3.forceSimulation(data.nodes).force('link',d3.forceLink(data.links).id(d=>d.id)).force('charge',d3.forceManyBody().strength(-200)).force('center',d3.forceCenter(w/2,h/2));");
        sb.AppendLine("const link=svg.append('g').selectAll('line').data(data.links).join('line').attr('stroke','#999').attr('stroke-opacity',0.6);");
        sb.AppendLine("const node=svg.append('g').selectAll('circle').data(data.nodes).join('circle').attr('r',5).attr('fill','#69b3a2').call(d3.drag().on('start',d=>{if(!d.active)sim.alphaTarget(0.3).restart();d.fx=d.x;d.fy=d.y;}).on('drag',d=>{d.fx=d3.event.x;d.fy=d3.event.y;}).on('end',d=>{if(!d.active)sim.alphaTarget(0);d.fx=null;d.fy=null;}));");
        sb.AppendLine("sim.on('tick',()=>{link.attr('x1',d=>d.source.x).attr('y1',d=>d.source.y).attr('x2',d=>d.target.x).attr('y2',d=>d.target.y);node.attr('cx',d=>d.x).attr('cy',d=>d.y);});");
        sb.AppendLine("</script></body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// 转义 DOT(Graphviz) 标签中的双引号 — 用于 BuildDot 的 label 属性（非 JSON，DOT 格式专用）。
    /// </summary>
    private static string EscapeDot(string s) => s.Replace("\"", "\\\"");

    private static string BuildWiki(IndexSnapshot snap) {
        var sb = new System.Text.StringBuilder();
        var communities = GraphAnalytics.DetectCommunities(snap);
        sb.AppendLine("# Code Architecture Wiki");
        sb.AppendLine();
        sb.AppendLine($"- **Symbols**: {snap.SymbolsByFqn.Count}");
        sb.AppendLine($"- **Call edges**: {snap.CallEdges.Count}");
        sb.AppendLine($"- **Communities**: {communities.Count}");
        sb.AppendLine();
        if (communities.Count == 0) {
            sb.AppendLine("> No communities detected. Build the index first.");
            return sb.ToString();
        }
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append(BuildCommunityTable(communities));
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();
        var communityOf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in communities)
            foreach (var m in c.Members) communityOf[m] = c.CommunityId;
        AppendCommunitySections(sb, snap, communities, communityOf);
        return sb.ToString();
    }

    private static string BuildCommunityTable(List<CommunityInfo> communities) {
        var communityTable = new MarkdownTableBuilder()
            .WithTitle("Community Overview")
            .AddHeader("#", "Members", "Internal Edges", "External Edges", "Cohesion");
        foreach (var c in communities) {
            var total = c.InternalEdges + c.ExternalEdges;
            var cohesion = total > 0 ? (double)c.InternalEdges / total : 0;
            communityTable.AddRow(c.CommunityId.ToString(), c.MemberCount.ToString(), c.InternalEdges.ToString(),
                c.ExternalEdges.ToString(), $"{cohesion:P0}");
        }
        return communityTable.Build();
    }

    private static void AppendCommunitySections(
        System.Text.StringBuilder sb, IndexSnapshot snap, List<CommunityInfo> communities,
        Dictionary<string, int> communityOf) {
        for (var i = 0; i < communities.Count; i++) {
            var c = communities[i];
            sb.AppendLine($"## Community {c.CommunityId} ({c.MemberCount} members)");
            sb.AppendLine();
            AppendCommunitySymbols(sb, snap, c);
            if (c.ExternalEdges > 0) {
                var deps = BuildExternalDeps(c, snap, communityOf);
                if (deps.Count > 0) {
                    sb.AppendLine("**Dependencies on other communities:**");
                    sb.AppendLine();
                    foreach (var (targetCid, edgeCount2) in deps.OrderByDescending(d => d.Value)) {
                        sb.AppendLine($"- Community {targetCid}: {edgeCount2} call(s)");
                    }
                    sb.AppendLine();
                }
            }
            if (i < communities.Count - 1) {
                sb.AppendLine("---");
                sb.AppendLine();
            }
        }
    }

    private static void AppendCommunitySymbols(System.Text.StringBuilder sb, IndexSnapshot snap, CommunityInfo c) {
        var typeGroups = new Dictionary<SymbolKind, List<SymbolInfo>>();
        foreach (var fqn in c.Members) {
            if (snap.SymbolsByFqn.TryGetValue(fqn, out var sym)) {
                if (!typeGroups.TryGetValue(sym.Kind, out var list)) {
                    list = [];
                    typeGroups[sym.Kind] = list;
                }
                list.Add(sym);
            }
        }
        if (typeGroups.Count == 0) {
            sb.AppendLine("> No symbol details available for this community.");
            sb.AppendLine();
            return;
        }
        foreach (var (kind, syms) in typeGroups.OrderBy(k => k.Key.ToString())) {
            sb.AppendLine($"### {kind}s ({syms.Count})");
            sb.AppendLine();
            foreach (var sym in syms.OrderBy(s => s.FullyQualifiedName)) {
                var shortFile = ShortenPath(sym.FilePath);
                sb.AppendLine($"- `{sym.Name}` — {shortFile}:{sym.StartLine}");
            }
            sb.AppendLine();
        }
    }

    private static string ShortenPath(string filePath) {
        var idx = filePath.LastIndexOf("src/", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) return filePath[(idx + 4)..];
        idx = filePath.LastIndexOf("tests/", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) return filePath[(idx + 6)..];
        var sep = filePath.LastIndexOfAny(['/', '\\']);
        return sep >= 0 ? filePath[(sep + 1)..] : filePath;
    }

    /// <summary>
    /// 构建社区外部依赖字典（提取以扁平化嵌套）
    /// </summary>
    private static Dictionary<int, int> BuildExternalDeps(
        CommunityInfo c, IndexSnapshot snap, Dictionary<string, int> communityOf) {
        var deps = new Dictionary<int, int>();
        foreach (var m in c.Members) {
            if (!snap.CallsByCaller.TryGetValue(m, out var outEdges)) continue;
            foreach (var e in outEdges) {
                if (!communityOf.TryGetValue(e.CalleeSymbol, out var targetCid) || targetCid == c.CommunityId) continue;
                deps.TryGetValue(targetCid, out var count);
                deps[targetCid] = count + 1;
            }
        }
        return deps;
    }
}

/// <summary>
/// D3.js 力导向图节点 DTO — {id, group}。
/// </summary>
public sealed record D3NodeDto(string Id, int Group);

/// <summary>
/// D3.js 力导向图边 DTO — {source, target}。
/// </summary>
public sealed record D3LinkDto(string Source, string Target);

/// <summary>
/// D3.js 力导向图数据容器 DTO — {nodes, links}。
/// </summary>
public sealed record D3GraphDataDto(List<D3NodeDto> Nodes, List<D3LinkDto> Links);

/// <summary>
/// 图可视化 JSON 上下文 — AOT 源生成器（camelCase 命名，对齐 D3.js 字段 id/group/source/target/nodes/links）。
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(D3GraphDataDto))]
internal sealed partial class GraphVizJsonContext : JsonSerializerContext;