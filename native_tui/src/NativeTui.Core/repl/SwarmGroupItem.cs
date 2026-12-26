namespace NativeTui.Core.Repl;

/// <summary>
/// 蜂群编队内联树卡片 — 在主对话流中以树形结构展示蜂群节点（支持嵌套缩进、DAG 依赖标注、
/// 运行态闪烁、组头折叠与点击节点原地展开详情）。
/// </summary>
public sealed class SwarmGroupItem(string swarmId, string formation) : IScrollItem, ITextMatchable, IAnimatable
{
    public const string HeaderHitPrefix = "swarm-header:";
    public const string NodeHitPrefix = "swarm-node:";

    private IReadOnlyList<SwarmNodeSnapshot> _nodes = [];
    private int _elapsedMs;

    /// <summary>蜂群唯一标识。</summary>
    public string SwarmId { get; } = swarmId;

    /// <summary>编队形态名（parallel / pipeline / dag / hierarchical 等）。</summary>
    public string Formation { get; set; } = formation;

    /// <summary>当前节点快照列表。</summary>
    public IReadOnlyList<SwarmNodeSnapshot> Nodes => _nodes;

    /// <summary>编队树是否展开（点击组头可折叠/展开）。</summary>
    public bool IsExpanded { get; set; } = true;

    /// <summary>当前展开详情的节点 Id（null = 仅显示紧凑树行）。</summary>
    public string? ExpandedNodeId { get; private set; }

    /// <summary>鼠标当前悬停的命中标识（组头或单节点）。</summary>
    public string? HoveredHitId { get; set; }

    /// <summary>动画时钟（运行中节点 ● 闪烁消费）。</summary>
    public long AnimTimeMs { get; set; }

    /// <summary>原地更新编队快照（保持滚动位置不跳动）。</summary>
    public void ApplySnapshot(string formation, IReadOnlyList<SwarmNodeSnapshot> nodes, int elapsedMs)
    {
        if (!string.IsNullOrWhiteSpace(formation))
        {
            Formation = formation;
        }

        _nodes = nodes;
        _elapsedMs = Math.Max(0, elapsedMs);
    }

    /// <summary>点击节点行时切换该节点详情展开态。</summary>
    public void ToggleNodeDetail(string nodeId) =>
        ExpandedNodeId = string.Equals(ExpandedNodeId, nodeId, StringComparison.Ordinal) ? null : nodeId;

    /// <summary>内容高度 = margin 1 + 组头 1 + (展开时：节点行数 + 展开节点详情行数)。</summary>
    public int MeasureHeight(int width)
    {
        if (!IsExpanded || _nodes.Count == 0)
        {
            return 2;
        }

        var rows = 2 + _nodes.Count;
        if (ExpandedNodeId is not null && FindNode(ExpandedNodeId) is not null)
        {
            rows += 2;
        }

        return rows;
    }

    /// <summary>渲染：margin 留空 → 组头行 → 树形节点行（含可选节点详情抽屉）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var headerRow = frame.Y + 1;
        var isRunning = _nodes.Any(static n => IsRunningState(n.State));
        var hasError = _nodes.Any(static n => n.IsError || IsFailedState(n.State));
        var totalTokens = _nodes.Sum(static n => n.Tokens);
        MessageRenderer.RenderSwarmHeader(
            screen,
            frame with { Y = headerRow, Height = 1 },
            theme,
            Formation,
            running: _nodes.Count(static n => IsRunningState(n.State)),
            done: _nodes.Count(static n => IsDoneState(n.State)),
            failed: _nodes.Count(static n => n.IsError || IsFailedState(n.State)),
            total: _nodes.Count,
            totalTokens: totalTokens,
            elapsedMs: _elapsedMs,
            isActive: isRunning,
            hasError: hasError,
            expanded: IsExpanded,
            animTimeMs: AnimTimeMs);
        if (HoveredHitId == HeaderHitId)
        {
            ToolCallItem.ApplyRowUnderline(screen, headerRow, frame.X, frame.Right);
        }

        if (!IsExpanded)
        {
            return;
        }

        var row = headerRow + 1;
        for (var i = 0; i < _nodes.Count; i++)
        {
            var node = _nodes[i];
            var isLast = i == _nodes.Count - 1;
            var isNodeExpanded = string.Equals(ExpandedNodeId, node.NodeId, StringComparison.Ordinal);
            MessageRenderer.RenderSwarmNodeLine(
                screen,
                frame with { Y = row, Height = 1 },
                theme,
                node,
                isLast,
                isRunning: IsRunningState(node.State),
                isDone: IsDoneState(node.State),
                isWaiting: IsWaitingState(node.State),
                isExpanded: isNodeExpanded,
                animTimeMs: AnimTimeMs);
            if (HoveredHitId == NodeHitId(node.NodeId))
            {
                ToolCallItem.ApplyRowUnderline(screen, row, frame.X, frame.Right);
            }

            row++;
            if (isNodeExpanded)
            {
                MessageRenderer.RenderSwarmNodeDetail(screen, frame with { Y = row, Height = 2 }, theme, node);
                row += 2;
            }
        }
    }

    /// <summary>组头或节点全文匹配（transcript 搜索消费）。</summary>
    public bool ContainsText(string query) =>
        SwarmId.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Formation.Contains(query, StringComparison.OrdinalIgnoreCase)
        || _nodes.Any(n => n.Role.Contains(query, StringComparison.OrdinalIgnoreCase)
            || n.Goal.Contains(query, StringComparison.OrdinalIgnoreCase));

    private SwarmNodeSnapshot? FindNode(string nodeId)
    {
        for (var i = 0; i < _nodes.Count; i++)
        {
            if (string.Equals(_nodes[i].NodeId, nodeId, StringComparison.Ordinal))
            {
                return _nodes[i];
            }
        }

        return null;
    }

    /// <summary>组头命中标识（供 MouseController 反查）。</summary>
    public string HeaderHitId => $"{HeaderHitPrefix}{SwarmId}";

    /// <summary>节点行命中标识。</summary>
    public string NodeHitId(string nodeId) => $"{NodeHitPrefix}{SwarmId}:{nodeId}";

    /// <summary>注册组头与各节点的精确命中矩形（由 ReplView 渲染结算后调用）。</summary>
    public void RegisterHitTargets(HitTestRegistry registry, Rect frame)
    {
        var headerRow = frame.Y + 1;
        if (headerRow >= 0 && headerRow < registry.Count + screenRowsGuard)
        {
            // 由 ReplView 统一按屏幕行注册，见 RegisterVisibleHitTargets(screenRows)
        }
    }

    private const int screenRowsGuard = 0;

    /// <summary>向命中表注册本帧可见的组头与节点行矩形。</summary>
    public void RegisterVisibleHitTargets(HitTestRegistry registry, Rect frame, int screenRows)
    {
        var headerRow = frame.Y + 1;
        if (frame.Width >= 1 && headerRow >= 0 && headerRow < screenRows)
        {
            registry.Register(HeaderHitId, headerRow, frame.X, frame.Width, 1);
        }

        if (!IsExpanded)
        {
            return;
        }

        var row = headerRow + 1;
        for (var i = 0; i < _nodes.Count; i++)
        {
            if (frame.Width >= 1 && row >= 0 && row < screenRows)
            {
                registry.Register(NodeHitId(_nodes[i].NodeId), row, frame.X, frame.Width, 1);
            }

            row++;
            if (string.Equals(ExpandedNodeId, _nodes[i].NodeId, StringComparison.Ordinal))
            {
                row += 2;
            }
        }
    }

    private static bool IsRunningState(string state) =>
        state.Equals("running", StringComparison.OrdinalIgnoreCase)
        || state.Equals("active", StringComparison.OrdinalIgnoreCase)
        || state.Equals("in_progress", StringComparison.OrdinalIgnoreCase);

    private static bool IsDoneState(string state) =>
        state.Equals("completed", StringComparison.OrdinalIgnoreCase)
        || state.Equals("done", StringComparison.OrdinalIgnoreCase)
        || state.Equals("succeeded", StringComparison.OrdinalIgnoreCase);

    private static bool IsFailedState(string state) =>
        state.Equals("failed", StringComparison.OrdinalIgnoreCase)
        || state.Equals("error", StringComparison.OrdinalIgnoreCase)
        || state.Equals("cancelled", StringComparison.OrdinalIgnoreCase);

    private static bool IsWaitingState(string state) =>
        state.Equals("waiting", StringComparison.OrdinalIgnoreCase)
        || state.Equals("waiting_permission", StringComparison.OrdinalIgnoreCase)
        || state.Equals("paused", StringComparison.OrdinalIgnoreCase);
}
