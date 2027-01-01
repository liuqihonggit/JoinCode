namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 提示词资源目录 — 加载完成后冻结的只读集合，提供按名查找与参数渲染。
/// <para>
/// 全部失败路径都是 fail-closed：找不到模板、缺参数、传了未声明参数一律抛错。
/// 提示词变空或参数错位在运行时极难察觉（模型照样能编出答案），
/// 因此这里宁可让调用点在第一时间炸掉。
/// </para>
/// </summary>
public sealed partial class PromptResourceCatalog {
    private readonly FrozenDictionary<string, PromptResource> _resources;
    private readonly FrozenDictionary<PromptSlot, PromptResource[]> _slotFragments;

    internal PromptResourceCatalog(FrozenDictionary<string, PromptResource> resources) {
        _resources = resources;
        _slotFragments = BuildSlotIndex(resources);
    }

    /// <summary>空目录 — 用于「该程序集没有嵌入任何提示词」的场景。</summary>
    public static PromptResourceCatalog Empty { get; } =
        new(FrozenDictionary<string, PromptResource>.Empty);

    /// <summary>资源总数。</summary>
    public int Count => _resources.Count;

    /// <summary>全部资源名（按序数排序）。</summary>
    public IReadOnlyCollection<string> Names => _resources.Keys;

    /// <summary>按类别枚举资源。</summary>
    /// <param name="kind">资源类别。</param>
    /// <returns>该类别下的全部资源。</returns>
    public IEnumerable<PromptResource> OfKind(PromptResourceKind kind) =>
        _resources.Values.Where(r => r.Kind == kind);

    /// <summary>取某槽位下的片段（已按 priority 降序、name 序数升序排好）；槽位无片段返回空列表。</summary>
    /// <param name="slot">槽位。</param>
    /// <returns>有序片段列表。</returns>
    public IReadOnlyList<PromptResource> GetSlotFragments(PromptSlot slot) =>
        _slotFragments.TryGetValue(slot, out var fragments) ? fragments : Array.Empty<PromptResource>();

    /// <summary>
    /// 按槽位自动装配提示词：取该槽全部片段，各自按声明参数渲染后以空行连接。
    /// </summary>
    /// <param name="slot">槽位。</param>
    /// <param name="arguments">参数表；每个片段只取自己 <c>params</c> 声明的参数，传入槽位内无人声明的参数或缺参即抛错。</param>
    /// <returns>装配后的提示词正文。</returns>
    public string RenderSlot(PromptSlot slot, IReadOnlyDictionary<string, string>? arguments = null) {
        var fragments = GetSlotFragments(slot);
        if (fragments.Count == 0) {
            var knownSlots = _slotFragments.Count == 0
                ? "（无）"
                : string.Join(", ", _slotFragments.Keys.Select(s => s.ToValue()).OrderBy(s => s, StringComparer.Ordinal));
            throw new InvalidOperationException(
                $"[PROMPT-SLOT-EMPTY] 槽位 '{slot.ToValue()}' 没有任何片段，无法装配。已装配槽位: {knownSlots}");
        }

        var args = arguments ?? FrozenDictionary<string, string>.Empty;
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fragment in fragments) {
            foreach (var parameter in fragment.Parameters) {
                declared.Add(parameter);
            }
        }
        foreach (var key in args.Keys) {
            if (!declared.Contains(key)) {
                throw new InvalidOperationException(
                    $"[PROMPT-ARG-UNKNOWN] 槽位 '{slot.ToValue()}' 的片段均未声明参数 '{key}'。槽位声明: {FormatParameters(declared.OrderBy(p => p, StringComparer.Ordinal).ToList())}");
            }
        }

        var parts = new List<string>(fragments.Count);
        foreach (var fragment in fragments) {
            var own = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var parameter in fragment.Parameters) {
                if (args.TryGetValue(parameter, out var value)) {
                    own[parameter] = value;
                }
            }
            parts.Add(RenderText($"slot:{slot.ToValue()}/{fragment.Name}", fragment, fragment.Content, own));
        }
        return string.Join("\n\n", parts);
    }

    private static FrozenDictionary<PromptSlot, PromptResource[]> BuildSlotIndex(
        FrozenDictionary<string, PromptResource> resources) {
        var buckets = new Dictionary<PromptSlot, List<PromptResource>>();
        foreach (var resource in resources.Values) {
            if (resource.Kind != PromptResourceKind.Fragment) continue;
            foreach (var slot in resource.Slots) {
                if (!buckets.TryGetValue(slot, out var list)) {
                    list = [];
                    buckets[slot] = list;
                }
                list.Add(resource);
            }
        }

        var index = new Dictionary<PromptSlot, PromptResource[]>(buckets.Count);
        foreach (var pair in buckets) {
            index[pair.Key] = pair.Value
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Name, StringComparer.Ordinal)
                .ToArray();
        }
        return index.ToFrozenDictionary();
    }

    /// <summary>尝试按名取资源。</summary>
    /// <param name="name">资源名。</param>
    /// <param name="resource">命中的资源。</param>
    /// <returns>是否命中。</returns>
    public bool TryGet(string name, [NotNullWhen(true)] out PromptResource? resource) =>
        _resources.TryGetValue(name, out resource);

    /// <summary>按名取资源，缺失即抛错。</summary>
    /// <param name="name">资源名。</param>
    /// <returns>命中的资源。</returns>
    public PromptResource GetRequired(string name) {
        if (_resources.TryGetValue(name, out var resource)) {
            return resource;
        }

        var known = _resources.Count == 0 ? "（空）" : string.Join(", ", _resources.Keys.OrderBy(k => k, StringComparer.Ordinal));
        throw new InvalidOperationException(
            $"[PROMPT-MISSING] 未找到提示词资源 '{name}'。已加载: {known}");
    }

    /// <summary>按名取正文（不含参数渲染）。</summary>
    /// <param name="name">资源名。</param>
    /// <returns>正文。</returns>
    public string GetContent(string name) => GetRequired(name).Content;

    /// <summary>
    /// 按名渲染主正文 — 替换全部 <c>{{参数}}</c> 占位符。
    /// </summary>
    /// <param name="name">资源名。</param>
    /// <param name="arguments">参数表；正文里出现的占位符必须全部提供，且不得传入未声明参数。</param>
    /// <returns>渲染后的正文。</returns>
    public string Render(string name, IReadOnlyDictionary<string, string>? arguments = null) {
        var resource = GetRequired(name);
        return RenderText(name, resource, resource.Content, arguments);
    }

    /// <summary>按名取附加文本块（<c>blocks</c>）原文。</summary>
    /// <param name="name">资源名。</param>
    /// <param name="block">块名。</param>
    /// <returns>块正文。</returns>
    public string GetBlock(string name, string block) => RequireBlock(GetRequired(name), block);

    /// <summary>按名渲染附加文本块（<c>blocks</c>）。</summary>
    /// <param name="name">资源名。</param>
    /// <param name="block">块名。</param>
    /// <param name="arguments">参数表；块正文里出现的占位符必须全部提供，且不得传入未声明参数。</param>
    /// <returns>渲染后的块正文。</returns>
    public string RenderBlock(string name, string block, IReadOnlyDictionary<string, string>? arguments = null) {
        var resource = GetRequired(name);
        return RenderText(name, resource, RequireBlock(resource, block), arguments);
    }

    private static string RequireBlock(PromptResource resource, string block) {
        if (resource.Blocks.TryGetValue(block, out var text)) {
            return text;
        }

        var known = resource.Blocks.Count == 0
            ? "（无）"
            : string.Join(", ", resource.Blocks.Keys.OrderBy(k => k, StringComparer.Ordinal));
        throw new InvalidOperationException(
            $"[PROMPT-BLOCK-MISSING] 提示词 '{resource.Name}' 没有块 '{block}'。已声明: {known}");
    }

    private static string RenderText(
        string name,
        PromptResource resource,
        string text,
        IReadOnlyDictionary<string, string>? arguments) {
        var args = arguments ?? FrozenDictionary<string, string>.Empty;

        foreach (var key in args.Keys) {
            if (!resource.Parameters.Contains(key, StringComparer.Ordinal)) {
                throw new InvalidOperationException(
                    $"[PROMPT-ARG-UNKNOWN] 提示词 '{name}' 未声明参数 '{key}'。已声明: {FormatParameters(resource.Parameters)}");
            }
        }

        foreach (var placeholder in ExtractPlaceholders(text)) {
            if (!args.ContainsKey(placeholder)) {
                throw new InvalidOperationException(
                    $"[PROMPT-ARG-MISSING] 提示词 '{name}' 缺少参数 '{placeholder}'。已声明: {FormatParameters(resource.Parameters)}");
            }
        }

        return PlaceholderRegex().Replace(text, match => args[match.Groups[1].Value]);
    }

    /// <summary>提取正文中的全部占位符名（去重、保持出现顺序）。</summary>
    /// <param name="content">正文。</param>
    /// <returns>占位符名列表。</returns>
    internal static IReadOnlyList<string> ExtractPlaceholders(string content) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();
        foreach (Match match in PlaceholderRegex().Matches(content)) {
            var name = match.Groups[1].Value;
            if (seen.Add(name)) {
                ordered.Add(name);
            }
        }
        return ordered;
    }

    /// <summary>正文占位符的正则 — <c>{{name}}</c>，允许内部空白。</summary>
    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();

    private static string FormatParameters(IReadOnlyList<string> parameters) =>
        parameters.Count == 0 ? "（无）" : string.Join(", ", parameters);
}
