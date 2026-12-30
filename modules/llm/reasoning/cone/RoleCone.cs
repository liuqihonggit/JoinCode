namespace JoinCode.Reasoning.Cone;

/// <summary>
/// 角色视锥 — 每个角色的有限上下文窗口，管理片段的折叠与展开
/// </summary>
public sealed class RoleCone {
    /// <summary>
    /// 角色名称
    /// </summary>
    public required AgentRole RoleName { get; init; }

    /// <summary>
    /// 视锥窗口大小 — 同时可见的最大片段数
    /// </summary>
    public int MaxVisibleFragments { get; init; } = 5;

    /// <summary>
    /// 折叠分支数阈值 — 分支数超过此值时自动生成桥接摘要
    /// </summary>
    public int FoldBranchThreshold { get; init; } = 3;

    /// <summary>
    /// 折叠深度阈值 — 深度超过此值时自动折叠
    /// </summary>
    public int FoldDepthThreshold { get; init; } = 5;

    private readonly List<string> _activeFragmentIds = [];
    private readonly HashSet<string> _activeSet = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandedSet = new(StringComparer.Ordinal);
    /// <summary>
    /// 当前激活的片段ID列表（有序，按载入顺序）
    /// </summary>
    public IReadOnlyList<string> ActiveFragmentIds => _activeFragmentIds;

    private readonly Dictionary<string, ObservationFragment> _allFragments = [];
    /// <summary>
    /// 所有历史片段（可能被折叠）
    /// </summary>
    public IReadOnlyDictionary<string, ObservationFragment> AllFragments => _allFragments;

    /// <summary>
    /// 添加新片段到视锥（自动管理折叠）
    /// </summary>
    public void AddFragment(ObservationFragment fragment) {
        fragment.LoadOrder = _allFragments.Count + 1;
        _allFragments[fragment.FragmentId.Value] = fragment;
        _activeFragmentIds.Add(fragment.FragmentId.Value);
        _activeSet.Add(fragment.FragmentId.Value);
        if (fragment.IsExpanded) _expandedSet.Add(fragment.FragmentId.Value);

        if (_activeFragmentIds.Count > MaxVisibleFragments) {
            FoldOldestFragment();
        }
    }

    /// <summary>
    /// 折叠最旧片段 — 生成摘要但保留数据
    /// </summary>
    public void FoldOldestFragment() {
        if (_activeFragmentIds.Count == 0) return;

        var oldestId = _activeFragmentIds[0];
        if (!_allFragments.TryGetValue(oldestId, out var oldest)) return;

        oldest.FoldedSummary = FormFoldedSummary(oldest);
        oldest.IsExpanded = false;
        _expandedSet.Remove(oldestId);

        _activeFragmentIds.RemoveAt(0);
        _activeSet.Remove(oldestId);
    }

    /// <summary>
    /// 尝试按条件展开某个片段（渐进式披露）
    /// </summary>
    /// <param name="fragmentId">片段标识</param>
    /// <param name="triggerCondition">触发条件</param>
    /// <param name="fragment">展开的片段</param>
    /// <returns>片段存在且条件匹配返回 true</returns>
    public bool TryExpandFragment(FragmentId fragmentId, string triggerCondition, [NotNullWhen(true)] out ObservationFragment? fragment) {
        fragment = null;
        if (!_allFragments.TryGetValue(fragmentId.Value, out var found))
            return false;

        if (triggerCondition == "*" ||
            string.IsNullOrEmpty(found.ExpandCondition) ||
            found.ExpandCondition.Contains(triggerCondition, StringComparison.OrdinalIgnoreCase)) {
            found.IsExpanded = true;
            _expandedSet.Add(fragmentId.Value);
            if (_activeSet.Add(fragmentId.Value)) {
                _activeFragmentIds.Add(fragmentId.Value);
            }
            fragment = found;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 获取当前视锥的LLM友好输入（只含可见片段）
    /// </summary>
    public string GetConeContext() {
        var candidates = new List<ObservationFragment>();
        foreach (var id in _expandedSet.Concat(_activeSet).Distinct(StringComparer.Ordinal)) {
            if (_allFragments.TryGetValue(id, out var fragment)) candidates.Add(fragment);
        }
        var visible = candidates.OrderBy(fragment => fragment.LoadOrder);

        return string.Join("\n---\n", visible.Select(f =>
            $"ID:{f.FragmentId}\n" +
            $"角色:{f.RoleChain}\n" +
            $"摘要:{f.FoldedSummary}\n" +
            $"指纹结论:{f.Fingerprint.OutputConclusion}\n" +
            $"置信度:{f.Fingerprint.Confidence:F2}\n" +
            $"原始文:{(f.RawText.Length > 50 ? f.RawText.SafeTruncate(50) : f.RawText)}"));
    }

    /// <summary>
    /// 获取当前视锥中所有激活片段的结论列表
    /// </summary>
    public IEnumerable<string> GetActiveConclusions() {
        return _activeFragmentIds
            .Where(id => _allFragments.ContainsKey(id))
            .Select(id => _allFragments[id].Fingerprint.OutputConclusion);
    }

    private static string FormFoldedSummary(ObservationFragment fragment) {
        return $"[折叠] {fragment.Fingerprint.OutputConclusion} -> 置信度:{fragment.Fingerprint.Confidence:F2}";
    }

    /// <summary>清空激活片段列表（仅测试用）。</summary>
    internal void ClearActiveFragmentIdsForTest() {
        _activeFragmentIds.Clear();
        _activeSet.Clear();
    }

    /// <summary>添加激活片段ID（仅测试用）。</summary>
    internal void AddActiveFragmentIdForTest(string id) {
        _activeFragmentIds.Add(id);
        _activeSet.Add(id);
    }
}