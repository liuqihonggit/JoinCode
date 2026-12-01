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

    internal PromptResourceCatalog(FrozenDictionary<string, PromptResource> resources) {
        _resources = resources;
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
    /// 按名渲染正文 — 替换全部 <c>{{参数}}</c> 占位符。
    /// </summary>
    /// <param name="name">资源名。</param>
    /// <param name="arguments">参数表；资源声明了参数时不得缺失，也不得传入未声明参数。</param>
    /// <returns>渲染后的正文。</returns>
    public string Render(string name, IReadOnlyDictionary<string, string>? arguments = null) {
        var resource = GetRequired(name);
        var args = arguments ?? FrozenDictionary<string, string>.Empty;

        foreach (var key in args.Keys) {
            if (!resource.Parameters.Contains(key, StringComparer.Ordinal)) {
                throw new InvalidOperationException(
                    $"[PROMPT-ARG-UNKNOWN] 提示词 '{name}' 未声明参数 '{key}'。已声明: {FormatParameters(resource.Parameters)}");
            }
        }

        foreach (var parameter in resource.Parameters) {
            if (!args.ContainsKey(parameter)) {
                throw new InvalidOperationException(
                    $"[PROMPT-ARG-MISSING] 提示词 '{name}' 缺少参数 '{parameter}'。已声明: {FormatParameters(resource.Parameters)}");
            }
        }

        return PlaceholderRegex().Replace(resource.Content, match => args[match.Groups[1].Value]);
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
