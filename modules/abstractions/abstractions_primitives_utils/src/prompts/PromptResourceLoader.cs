namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 外部提示词来源 — 由调用方读好内容后传入，加载器本身不触盘（便于纯内存测试）。
/// </summary>
/// <param name="Source">来源标识（通常为文件绝对路径），用于错误定位与覆盖日志。</param>
/// <param name="Text">文件全文。</param>
public readonly record struct PromptResourceSource(string Source, string Text);

/// <summary>
/// 提示词资源加载器 — 从程序集内嵌资源 + 外部目录覆盖，构建冻结的 <see cref="PromptResourceCatalog"/>。
/// <para>
/// 数据源为 <c>resources/prompts/{templates,sections,dtot}/**/*.yml</c>（内嵌），
/// 可通过环境变量 <c>JCC_PROMPT_DIR</c> 指向外部目录做<b>同名整体覆盖</b>——
/// 与 profile 的覆盖语义一致，调提示词不必重编译。
/// </para>
/// <para>
/// 全部校验在加载期完成并 fail-closed：缺字段、类型不符、占位符未声明、重名、外部目录为空都会直接抛错。
/// </para>
/// </summary>
public static partial class PromptResourceLoader {
    /// <summary>模板类内嵌资源前缀。</summary>
    public const string TemplateResourcePrefix = "JoinCode.Prompts.Templates.";

    /// <summary>分区类内嵌资源前缀。</summary>
    public const string SectionResourcePrefix = "JoinCode.Prompts.Sections.";

    /// <summary>D-ToT 类内嵌资源前缀。</summary>
    public const string DToTResourcePrefix = "JoinCode.Prompts.DTot.";

    /// <summary>槽位片段类内嵌资源前缀（ADR 0270）。</summary>
    public const string FragmentResourcePrefix = "JoinCode.Prompts.Fragments.";

    private const string Extension = ".yml";

    private static readonly Lazy<PromptResourceCatalog> ConfiguredLazy = new(() => LoadConfigured());

    /// <summary>
    /// 默认目录 — 按 <c>JCC_PROMPT_DIR</c> 加载（未设置时只用内嵌资源）。
    /// </summary>
    public static PromptResourceCatalog Default => ConfiguredLazy.Value;

    /// <summary>按环境变量配置加载。</summary>
    /// <param name="assembly">内嵌资源所在程序集，缺省为当前程序集。</param>
    /// <returns>冻结后的目录。</returns>
    public static PromptResourceCatalog LoadConfigured(Assembly? assembly = null) {
        var configured = Environment.GetEnvironmentVariable(JccEnvVar.PromptExternalDir.ToValue());
        return string.IsNullOrWhiteSpace(configured)
            ? Load(assembly)
            : LoadFromDirectory(assembly, configured);
    }

    /// <summary>读取外部目录下的全部 <c>.yml</c> 并叠加到内嵌资源上。</summary>
    /// <param name="assembly">内嵌资源所在程序集。</param>
    /// <param name="directory">外部提示词目录；不存在或为空即抛错（fail-closed）。</param>
    /// <returns>冻结后的目录。</returns>
    public static PromptResourceCatalog LoadFromDirectory(Assembly? assembly, string directory) {
        if (string.IsNullOrWhiteSpace(directory)) {
            throw new InvalidOperationException("[PROMPT-DIR-EMPTY-ARG] 外部提示词目录为空字符串");
        }

        if (!Directory.Exists(directory)) {
            throw new InvalidOperationException(
                $"[PROMPT-DIR-NOT-FOUND] 外部提示词目录不存在: {directory}。" +
                $"处置: 修正 {JccEnvVar.PromptExternalDir.ToValue()}，或删除该环境变量以只用内嵌提示词。");
        }

        var allFiles = Directory
            .EnumerateFiles(directory, "*" + Extension, SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        if (allFiles.Count == 0) {
            throw new InvalidOperationException(
                $"[PROMPT-DIR-EMPTY] 外部提示词目录里没有任何 {Extension} 文件: {directory}。" +
                "处置: 放入提示词文件，或删除该环境变量。");
        }

        // DSG069：bots/ 子目录由 BotPromptCatalog 单独加载成独立目录，不混入 section/template 解析。
        var files = allFiles.Where(path => !IsUnderBotsDirectory(directory, path)).ToList();
        if (files.Count == 0)
            return Load(assembly);

        var sources = files
            .Select(path => new PromptResourceSource(path, File.ReadAllText(path)))
            .ToList();

        return Load(assembly, sources);
    }

    /// <summary>加载内嵌资源并按需叠加外部来源。</summary>
    /// <param name="assembly">内嵌资源所在程序集，缺省为当前程序集。</param>
    /// <param name="externalSources">外部覆盖来源（同名整体替换，新名新增）；可为 <see langword="null"/>。</param>
    /// <returns>冻结后的目录。</returns>
    public static PromptResourceCatalog Load(
        Assembly? assembly = null,
        IReadOnlyList<PromptResourceSource>? externalSources = null) {
        var asm = assembly ?? typeof(PromptResourceLoader).Assembly;
        var map = new Dictionary<string, PromptResource>(StringComparer.Ordinal);

        foreach (var resourceName in asm.GetManifestResourceNames()) {
            if (!resourceName.EndsWith(Extension, StringComparison.Ordinal)) continue;

            var fileName = ExtractName(resourceName);
            if (fileName is null) continue;

            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null) {
                throw new InvalidOperationException($"[PROMPT-RESOURCE-STREAM] 无法打开内嵌资源 '{resourceName}'");
            }

            using var reader = new StreamReader(stream);
            var record = Parse(reader.ReadToEnd(), fileName, $"embedded:{resourceName}");
            map[record.Name] = record;
        }

        if (externalSources is { Count: > 0 }) {
            var externalNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in externalSources) {
                var fileName = System.IO.Path.GetFileNameWithoutExtension(source.Source);
                var record = Parse(source.Text, fileName, source.Source);
                if (!externalNames.Add(record.Name)) {
                    throw new InvalidOperationException(
                        $"[PROMPT-DUPLICATE] 外部目录存在重名提示词 '{record.Name}'（{source.Source}）。" +
                        "提示词名必须全局唯一。");
                }
                map[record.Name] = record;
            }
        }

        var frozen = map.ToFrozenDictionary(StringComparer.Ordinal);
        return new PromptResourceCatalog(frozen);
    }

    private static bool IsUnderBotsDirectory(string root, string path) {
        var relative = System.IO.Path.GetRelativePath(root, path);
        var separator = relative.IndexOfAny([System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar]);
        if (separator <= 0) return false;
        return string.Equals(relative[..separator], "bots", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>从内嵌资源名解析出提示词名；非提示词前缀返回 <see langword="null"/>。</summary>
    private static string? ExtractName(string resourceName) {
        foreach (var prefix in new[] { TemplateResourcePrefix, SectionResourcePrefix, DToTResourcePrefix, FragmentResourcePrefix }) {
            if (resourceName.StartsWith(prefix, StringComparison.Ordinal)) {
                return System.IO.Path.GetFileNameWithoutExtension(resourceName[prefix.Length..]);
            }
        }
        return null;
    }

    /// <summary>解析单条提示词并做加载期校验（全部 fail-closed）。</summary>
    private static PromptResource Parse(string text, string nameHint, string source) {
        var root = SimpleYaml.ParseRoot(text, source);

        var name = SimpleYaml.RequireScalar(root, "name", source);
        if (!IsValidName(name)) {
            throw SimpleYaml.Fail(source, root,
                $"字段 'name' 非法 '{name}'，只允许小写字母开头的小写字母/数字/下划线");
        }

        if (!string.Equals(name, nameHint, StringComparison.Ordinal)) {
            throw SimpleYaml.Fail(source, root,
                $"字段 'name' ('{name}') 与文件名 ('{nameHint}') 不一致；文件名必须等于 name");
        }

        var kind = ParseKind(SimpleYaml.RequireScalar(root, "kind", source), source, root);
        var category = SimpleYaml.TryGetScalar(root, "category");
        var description = SimpleYaml.TryGetScalar(root, "description") ?? string.Empty;
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 1;
        if (version < 1) {
            throw SimpleYaml.Fail(source, root, $"字段 'version' 必须 ≥ 1，实际为 {version}");
        }

        var parameters = SimpleYaml.GetScalarList(root, "params", source);
        var content = SimpleYaml.TryGetScalar(root, "content") ?? string.Empty;
        var slots = ParseSlots(root, source, kind);
        var priority = ParsePriority(root, source, kind);

        var blocksMap = SimpleYaml.TryGetMapping(root, "blocks", source);
        var blocks = new Dictionary<string, string>(StringComparer.Ordinal);
        if (blocksMap is not null) {
            foreach (var pair in SimpleYaml.GetScalarEntries(blocksMap, "blocks", source)) {
                blocks[pair.Key] = pair.Value;
            }
        }

        if (string.IsNullOrWhiteSpace(content) && blocks.Count == 0) {
            throw SimpleYaml.Fail(source, root,
                "缺少必填字段 'content'（或至少要提供一个 'blocks' 文本块）");
        }

        if (kind == PromptResourceKind.Fragment && string.IsNullOrWhiteSpace(content)) {
            throw SimpleYaml.Fail(source, root,
                "kind 'fragment' 必须提供非空 'content'（槽位装配只渲染 content，不读 blocks）");
        }

        ValidatePlaceholders(content, parameters, source, root, "content");

        return new PromptResource(
            name,
            kind,
            category,
            description,
            version,
            parameters,
            content,
            blocks.ToFrozenDictionary(StringComparer.Ordinal),
            slots,
            priority,
            source);
    }

    /// <summary>解析并校验 <c>slots</c>：fragment 必填非空且去重，其余类别禁止声明（fail-closed）。</summary>
    private static IReadOnlyList<PromptSlot> ParseSlots(YamlMappingNode root, string source, PromptResourceKind kind) {
        var rawSlots = SimpleYaml.GetScalarList(root, "slots", source);
        if (kind != PromptResourceKind.Fragment) {
            if (rawSlots.Count > 0) {
                throw SimpleYaml.Fail(source, root,
                    $"kind '{kind.ToValue()}' 不得声明 'slots'（只有 fragment 可以声明归属槽位）");
            }
            return Array.Empty<PromptSlot>();
        }

        if (rawSlots.Count == 0) {
            throw SimpleYaml.Fail(source, root,
                "kind 'fragment' 必须声明非空 'slots'（至少归属一个槽位）");
        }

        var seen = new HashSet<PromptSlot>();
        var parsed = new List<PromptSlot>(rawSlots.Count);
        foreach (var raw in rawSlots) {
            var slot = PromptSlotExtensions.FromValue(raw)
                ?? throw SimpleYaml.Fail(source, root,
                    $"字段 'slots' 含非法槽位 '{raw}'。合法值: {string.Join(", ", Enum.GetValues<PromptSlot>().Select(s => s.ToValue()))}");
            if (!seen.Add(slot)) {
                throw SimpleYaml.Fail(source, root, $"字段 'slots' 中槽位 '{raw}' 重复");
            }
            parsed.Add(slot);
        }
        return parsed;
    }

    /// <summary>解析并校验 <c>priority</c>：仅 fragment 可声明，缺省用 <see cref="PromptPriority.Default"/>。</summary>
    private static PromptPriority ParsePriority(YamlMappingNode root, string source, PromptResourceKind kind) {
        var declared = SimpleYaml.TryGetScalar(root, "priority");
        if (kind != PromptResourceKind.Fragment) {
            if (declared is not null) {
                throw SimpleYaml.Fail(source, root,
                    $"kind '{kind.ToValue()}' 不得声明 'priority'（只有 fragment 参与槽位排序）");
            }
            return PromptPriority.Default;
        }

        var raw = SimpleYaml.TryGetInt(root, "priority", source) ?? PromptPriority.Default.Value;
        if (!PromptPriority.TryParse(raw, out var priority)) {
            throw SimpleYaml.Fail(source, root,
                $"字段 'priority' 非法 {raw}：必须在 {PromptPriority.MinValue}-{PromptPriority.MaxValue} 之间");
        }
        return priority;
    }

    /// <summary>校验正文占位符必须全部在 <c>params</c> 中声明（fail-closed）。</summary>
    private static void ValidatePlaceholders(
        string text,
        IReadOnlyList<string> parameters,
        string source,
        YamlNode? node,
        string field) {
        foreach (var placeholder in PromptResourceCatalog.ExtractPlaceholders(text)) {
            if (!parameters.Contains(placeholder, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, node,
                    $"字段 '{field}' 的占位符 '{{{{{placeholder}}}}}' 未在 'params' 中声明。已声明: {FormatParameters(parameters)}");
            }
        }
    }

    private static PromptResourceKind ParseKind(string raw, string source, YamlNode node) => raw switch {
        "template" => PromptResourceKind.Template,
        "section" => PromptResourceKind.Section,
        "dtot" => PromptResourceKind.DToT,
        "fragment" => PromptResourceKind.Fragment,
        _ => throw SimpleYaml.Fail(source, node,
            $"字段 'kind' 非法 '{raw}'，合法值: template / section / dtot / fragment"),
    };

    private static bool IsValidName(string name) {
        if (name.Length == 0) return false;
        if (name[0] is < 'a' or > 'z') return false;
        foreach (var c in name) {
            if (c is >= 'a' and <= 'z') continue;
            if (c is >= '0' and <= '9') continue;
            if (c == '_') continue;
            return false;
        }
        return true;
    }

    private static string FormatParameters(IReadOnlyList<string> parameters) =>
        parameters.Count == 0 ? "（无）" : string.Join(", ", parameters);
}
