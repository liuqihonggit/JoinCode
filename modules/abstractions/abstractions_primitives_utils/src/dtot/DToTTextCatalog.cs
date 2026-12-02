namespace JoinCode.Abstractions.Utils;

/// <summary>
/// D-ToT 用户可见文案目录 — 从 <c>resources/dtot/texts.yml</c> 读取，运行时只做 <c>{{参数}}</c> 替换。
/// <para>
/// 本类只负责「块 → 文本」的通用能力（跨域共用，如 Brain 状态机与 Clock 换向门）；
/// 「用哪些块、按什么顺序拼」属于具体场景，由消费方决定。外部目录覆盖由调用方读取文本后传给 <see cref="Parse"/>。
/// </para>
/// </summary>
public sealed partial class DToTTextCatalog {
    /// <summary>文案内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.DToT.texts.yml";

    private static readonly Lazy<DToTTextCatalog> SharedLazy = new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly FrozenDictionary<string, string> _blocks;

    private DToTTextCatalog(FrozenDictionary<string, string> blocks) => _blocks = blocks;

    /// <summary>内嵌默认文案（进程内缓存）。</summary>
    public static DToTTextCatalog Default => SharedLazy.Value;

    private static DToTTextCatalog LoadEmbedded() =>
        Parse(ReadEmbedded(), "embedded:" + ResourceName);

    private static string ReadEmbedded() {
        var assembly = typeof(DToTTextCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[DTOT-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Primitives.Utils.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>解析文案 yml（纯内存，便于单测与外部覆盖）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>文案目录。</returns>
    public static DToTTextCatalog Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var blocksMap = SimpleYaml.TryGetMapping(root, "blocks", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'blocks'");
        var blocks = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in SimpleYaml.GetScalarEntries(blocksMap, "blocks", source)) {
            blocks[pair.Key] = pair.Value;
        }

        if (blocks.Count == 0) {
            throw SimpleYaml.Fail(source, root, "字段 'blocks' 不能为空");
        }

        return new DToTTextCatalog(blocks.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>取文案块原文（不含占位符替换）。</summary>
    /// <param name="name">块名。</param>
    /// <returns>块原文。</returns>
    public string Get(string name) {
        if (_blocks.TryGetValue(name, out var text)) {
            return text;
        }

        throw new InvalidOperationException($"[DTOT-TEXT-MISSING] 文案块 '{name}' 不存在");
    }

    /// <summary>渲染文案块 — 替换全部 <c>{{参数}}</c> 占位符。</summary>
    /// <param name="name">块名。</param>
    /// <param name="arguments">占位符取值。</param>
    /// <returns>渲染后的文本。</returns>
    public string Render(string name, params (string Name, string Value)[] arguments) {
        var text = Get(name);
        foreach (var (key, value) in arguments) {
            text = PlaceholderRegex().Replace(text, match =>
                string.Equals(match.Groups[1].Value, key, StringComparison.Ordinal) ? value : match.Value);
        }
        return text;
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();
}
