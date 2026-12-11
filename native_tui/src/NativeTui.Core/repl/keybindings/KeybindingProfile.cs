namespace NativeTui.Core.Repl.Keybindings;

/// <summary>
/// 键位绑定表 — (context, action) → 键序列列表（一 action 可多键）。
/// 对齐基准 keybindings/resolver.ts 查询语义：context 未命中回退 Global（键级回退 —
/// 精确 context 桶里没有该键绑定才查 Global 桶，Global 是兜底）；
/// 单键匹配只看单键绑定（序列键不拦截单键事件，对齐基准 resolveKey Phase 1 跳过 chord.length !== 1）。
/// <see cref="Default"/> 从基准 defaultBindings.ts 全量转录（非 feature 条件绑定 —
/// KAIROS/QUICK_SEARCH/TERMINAL_PANEL/MESSAGE_ACTIONS/VOICE_MODE 条件键不启用，action 枚举仍保留全量）。
/// </summary>
public sealed class KeybindingProfile
{
    /// <summary>(context, action) → 键序列数组（同键多行聚合，保持声明序）。</summary>
    private readonly FrozenDictionary<(KeybindingContext, KeybindingAction), KeyChord[]> _byAction;

    /// <summary>context → (键序列, action) 条目数组（按键反查索引 — MatchAction/序列查询用）。</summary>
    private readonly FrozenDictionary<KeybindingContext, (KeyChord Chord, KeybindingAction Action)[]> _byContext;

    /// <summary>
    /// 默认绑定表 — 基准 defaultBindings.ts 全量转录（116 条，见 <see cref="DefaultRows"/> 各行基准行号注释）。
    /// 首次访问触发常量键位串解析（转录笔误会抛 FormatException 立即暴露 — 开心路径断言语义）。
    /// </summary>
    public static KeybindingProfile Default { get; } = Of(
        DefaultRows().Select(row => (row.Context, row.Action, KeyChord.Parse(row.Keys))));

    /// <summary>私有构造 — 经 <see cref="Of"/> 聚合构建。</summary>
    private KeybindingProfile(
        FrozenDictionary<(KeybindingContext, KeybindingAction), KeyChord[]> byAction,
        FrozenDictionary<KeybindingContext, (KeyChord Chord, KeybindingAction Action)[]> byContext)
    {
        _byAction = byAction;
        _byContext = byContext;
    }

    /// <summary>
    /// 从绑定行聚合构建 profile：同 (context, action) 多行 → 多键位（声明序保持）；
    /// 同时建立按键反查索引。
    /// </summary>
    /// <param name="rows">绑定行集合。</param>
    /// <returns>聚合后的 profile。</returns>
    public static KeybindingProfile Of(IEnumerable<(KeybindingContext Context, KeybindingAction Action, KeyChord Chord)> rows)
    {
        var byAction = new Dictionary<(KeybindingContext, KeybindingAction), List<KeyChord>>();
        var byContext = new Dictionary<KeybindingContext, List<(KeyChord Chord, KeybindingAction Action)>>();
        foreach (var row in rows)
        {
            AddEntry(byAction, (row.Context, row.Action), row.Chord);
            AddEntry(byContext, row.Context, (row.Chord, row.Action));
        }

        return new KeybindingProfile(
            byAction.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.ToArray()),
            byContext.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.ToArray()));
    }

    /// <summary>展开为绑定行（internal — KeybindingLoader 合并默认表用；顺序不保证，消费方不依赖声明序）。</summary>
    internal IEnumerable<(KeybindingContext Context, KeybindingAction Action, KeyChord Chord)> Rows =>
        _byAction.SelectMany(pair => pair.Value.Select(chord => (pair.Key.Item1, pair.Key.Item2, chord)));

    /// <summary>
    /// 查询 action 的键序列列表（context 未命中回退 Global — 对齐基准 resolver.ts Global 兜底语义）。
    /// </summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="action">目标动作。</param>
    /// <returns>键序列列表（无绑定返回空列表；序列键与单键混排）。</returns>
    public IReadOnlyList<KeyChord> Resolve(KeybindingContext context, KeybindingAction action) =>
        _byAction.TryGetValue((context, action), out var chords)
            ? chords
            : _byAction.TryGetValue((KeybindingContext.Global, action), out var globalChords)
                ? globalChords
                : Array.Empty<KeyChord>();

    /// <summary>
    /// 单键反查 — 当前按键在 context 下触发的 action（键级回退 Global：精确 context 桶无该键绑定才查 Global 桶）。
    /// 序列键不参与（对齐基准 resolveKey 只匹配 chord.length === 1 — ctrl+x 单击不会误触发 ctrl+x ctrl+e）。
    /// </summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="key">当前按键。</param>
    /// <returns>命中的 action；无命中返回 null。</returns>
    public KeybindingAction? MatchAction(KeybindingContext context, KeyPress key)
    {
        foreach (var entry in Entries(context))
        {
            if (entry.Chord.Matches(key))
            {
                return entry.Action;
            }
        }

        return null;
    }

    /// <summary>序列挂起判定 — 该按键是否为 context（含 Global 回退）下任一序列键的首键（置前缀态等待后续）。</summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="key">当前按键。</param>
    /// <returns>存在以该键开头的序列键。</returns>
    public bool IsSequenceStart(KeybindingContext context, KeyPress key) =>
        Entries(context).Any(entry => entry.Chord.IsPrefix(key));

    /// <summary>序列完整触发判定 — 已按序列在 context（含 Global 回退）下命中的 action。</summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="pressed">已按下的完整按键序列。</param>
    /// <returns>命中的 action；无命中返回 null。</returns>
    public KeybindingAction? MatchSequence(KeybindingContext context, ReadOnlySpan<KeyPress> pressed)
    {
        foreach (var entry in Entries(context))
        {
            if (entry.Chord.MatchesSequence(pressed))
            {
                return entry.Action;
            }
        }

        return null;
    }

    /// <summary>遍历 context 桶 + Global 兜底桶的条目（键级回退的统一入口 — 查询 API 共用）。</summary>
    /// <param name="context">查询上下文。</param>
    /// <returns>精确桶在前、Global 兜底桶在后的条目流。</returns>
    private IEnumerable<(KeyChord Chord, KeybindingAction Action)> Entries(KeybindingContext context)
    {
        if (_byContext.TryGetValue(context, out var entries))
        {
            foreach (var entry in entries)
            {
                yield return entry;
            }
        }

        if (context != KeybindingContext.Global && _byContext.TryGetValue(KeybindingContext.Global, out var globalEntries))
        {
            foreach (var entry in globalEntries)
            {
                yield return entry;
            }
        }
    }

    /// <summary>聚合辅助 — 字典条目不存在则建列表后追加（避免 TryGetValue/双索引重复样板）。</summary>
    private static void AddEntry<TKey, TValue>(Dictionary<TKey, List<TValue>> map, TKey key, TValue value)
        where TKey : notnull
    {
        if (map.TryGetValue(key, out var list))
        {
            list.Add(value);
        }
        else
        {
            map[key] = [value];
        }
    }

    /// <summary>
    /// 默认绑定行 — 数据在 <c>native_tui/resources/default_keybindings.yml</c>；
    /// 条件键/平台分支约定见文件头注释。
    /// </summary>
    /// <returns>(上下文, 动作, 键位串) 默认绑定行。</returns>
    private static IEnumerable<(KeybindingContext Context, KeybindingAction Action, string Keys)> DefaultRows() =>
        KeybindingDefaultData.Default.Rows;

}
