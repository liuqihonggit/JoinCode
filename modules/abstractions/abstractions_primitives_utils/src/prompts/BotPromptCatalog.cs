namespace JoinCode.Abstractions.Utils;

/// <summary>Bot×Model 首次提示词命中层级（DSG069，固定四级回退）。</summary>
public enum BotPromptMatch {
    /// <summary>命中 bot 文件的 <c>models[model]</c> 专属提示词。</summary>
    BotModel,
    /// <summary>未命中模型字典，回退到 bot 文件的 <c>default</c>。</summary>
    BotDefault,
    /// <summary>无该 bot 文件，命中全局 <c>_default.yml</c> 的 <c>models[model]</c>。</summary>
    GlobalModel,
    /// <summary>兜底：全局 <c>_default.yml</c> 的 <c>default</c>。</summary>
    GlobalDefault,
}

/// <summary>一次 Bot×Model 提示词解析结果。</summary>
/// <param name="Prompt">命中的原始模板（尚未渲染占位符）。</param>
/// <param name="Bot">归一化后的 bot key。</param>
/// <param name="Model">归一化后的模型键（未提供时为空字符串）。</param>
/// <param name="Source">命中来源（用于诊断/验收）。</param>
/// <param name="Match">命中层级。</param>
public sealed record BotPromptResolution(
    string Prompt, string Bot, string Model, string Source, BotPromptMatch Match) {
    /// <summary>是否来自 bot 专属文件（BotModel / BotDefault）；false 表示全局兜底。</summary>
    public bool IsBotSpecific => Match is BotPromptMatch.BotModel or BotPromptMatch.BotDefault;
}

/// <summary>单个 bot 的首次提示词定义（DSG069）。</summary>
/// <param name="Bot">规范化 bot key（文件名）。</param>
/// <param name="Description">说明（可为空）。</param>
/// <param name="DefaultPrompt">默认首次提示词模板。</param>
/// <param name="Models">模型覆盖字典（key 已小写归一）。</param>
/// <param name="Source">来源标识。</param>
public sealed record BotPromptEntry(
    string Bot,
    string Description,
    string DefaultPrompt,
    IReadOnlyDictionary<string, string> Models,
    string Source);

/// <summary>
/// Bot×Model 首次提示词目录 — 一 bot 一 YAML 文件，<c>default</c> + <c>models</c> 字典覆盖。
/// <para>
/// 查找链固定为：<c>bot+model → bot default → global model → global default</c>；
/// 任何字典缺失都自动回退通用，不抛错。<c>_default.yml</c> 必须存在。
/// </para>
/// <para>
/// 加载期 fail-closed：文件名校验、字段 <c>bot</c> 与文件名一致、占位符白名单（task/bot/model）、
/// 模型键去重。外部调优复用 <c>JCC_PROMPT_DIR/bots/**.yml</c> 同名整体覆盖。
/// </para>
/// </summary>
public sealed class BotPromptCatalog {
    /// <summary>全局兜底 bot key / 文件名。</summary>
    public const string DefaultBotKey = "_default";

    /// <summary>内嵌资源前缀。</summary>
    public const string ResourcePrefix = "JoinCode.Prompts.Bots.";

    private static readonly Regex BotKeyPattern = new("^[a-z][a-z0-9_]*$", RegexOptions.Compiled);
    private static readonly Regex PlaceholderPattern = new(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedPlaceholders = new(StringComparer.Ordinal) { "task", "bot", "model" };
    private static readonly Lazy<BotPromptCatalog> ConfiguredLazy = new(LoadConfigured);

    private readonly FrozenDictionary<string, BotPromptEntry> _entries;

    private BotPromptCatalog(FrozenDictionary<string, BotPromptEntry> entries) => _entries = entries;

    /// <summary>按 <c>JCC_PROMPT_DIR</c> 加载（未设置时只用内嵌资源）。</summary>
    public static BotPromptCatalog Default => ConfiguredLazy.Value;

    /// <summary>按环境变量配置加载 — 外部目录存在 <c>bots/</c> 时与内嵌按 bot 同名整体覆盖。</summary>
    public static BotPromptCatalog LoadConfigured() {
        var configured = Environment.GetEnvironmentVariable(JccEnvVar.PromptExternalDir.ToValue());
        if (string.IsNullOrWhiteSpace(configured))
            return Load();

        if (!Directory.Exists(configured))
            throw new InvalidOperationException(
                $"[BOT-PROMPT-DIR-NOT-FOUND] 外部提示词目录不存在: {configured}。处置: 修正 {JccEnvVar.PromptExternalDir.ToValue()}。");

        var botsDir = System.IO.Path.Combine(configured, "bots");
        if (!Directory.Exists(botsDir))
            return Load();

        var files = Directory.EnumerateFiles(botsDir, "*.yml", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
        if (files.Count == 0)
            return Load();

        var sources = files.Select(path => new PromptResourceSource(path, File.ReadAllText(path))).ToList();
        return Load(externalSources: sources);
    }

    /// <summary>加载内嵌资源并按需叠加外部来源（同名 bot 整体覆盖）。</summary>
    public static BotPromptCatalog Load(
        Assembly? assembly = null,
        IReadOnlyList<PromptResourceSource>? externalSources = null) {
        var asm = assembly ?? typeof(BotPromptCatalog).Assembly;
        var map = new Dictionary<string, BotPromptEntry>(StringComparer.Ordinal);

        foreach (var resourceName in asm.GetManifestResourceNames()
                     .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal) && name.EndsWith(".yml", StringComparison.Ordinal))
                     .OrderBy(name => name, StringComparer.Ordinal)) {
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null)
                throw new InvalidOperationException($"[BOT-PROMPT-STREAM] 无法打开内嵌资源 '{resourceName}'");

            using var reader = new StreamReader(stream);
            var fileName = System.IO.Path.GetFileNameWithoutExtension(resourceName[ResourcePrefix.Length..]);
            var entry = Parse(reader.ReadToEnd(), fileName, $"embedded:{resourceName}");
            AddEntry(map, entry);
        }

        if (externalSources is { Count: > 0 }) {
            var externalNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in externalSources) {
                var fileName = System.IO.Path.GetFileNameWithoutExtension(source.Source);
                if (!externalNames.Add(fileName)) {
                    throw new InvalidOperationException(
                        $"[BOT-PROMPT-DUPLICATE] 外部目录存在重复 bot 提示词文件 '{fileName}'（{source.Source}）。");
                }
                var entry = Parse(source.Text, fileName, source.Source);
                map[entry.Bot] = entry; // 同名 bot 整体覆盖
            }
        }

        return new BotPromptCatalog(map.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>已注册的 bot key。</summary>
    public IReadOnlyCollection<string> Bots => _entries.Keys;

    /// <summary>取指定 bot 条目（key 自动归一化）；不存在返回 null。</summary>
    public BotPromptEntry? TryGet(string? bot) {
        var key = NormalizeBotKey(bot);
        return key.Length > 0 && _entries.TryGetValue(key, out var entry) ? entry : null;
    }

    /// <summary>
    /// 按固定四级链解析提示词；任何字典缺失都回退到全局 <c>_default.yml</c>。
    /// </summary>
    public BotPromptResolution Resolve(string? bot, string? model) {
        var botKey = NormalizeBotKey(bot);
        var modelKeys = NormalizeModelCandidates(model);
        var modelDisplay = modelKeys.Count > 0 ? modelKeys[0] : string.Empty;

        if (botKey.Length > 0 && _entries.TryGetValue(botKey, out var entry)) {
            foreach (var candidate in modelKeys) {
                if (entry.Models.TryGetValue(candidate, out var prompt))
                    return new BotPromptResolution(prompt, botKey, modelDisplay, $"{entry.Source}#models[{candidate}]", BotPromptMatch.BotModel);
            }
            return new BotPromptResolution(entry.DefaultPrompt, botKey, modelDisplay, $"{entry.Source}#default", BotPromptMatch.BotDefault);
        }

        if (!_entries.TryGetValue(DefaultBotKey, out var global))
            throw new InvalidOperationException("[BOT-PROMPT-NO-DEFAULT] 缺少全局兜底提示词 _default.yml");

        foreach (var candidate in modelKeys) {
            if (global.Models.TryGetValue(candidate, out var prompt))
                return new BotPromptResolution(prompt, botKey, modelDisplay, $"{global.Source}#models[{candidate}]", BotPromptMatch.GlobalModel);
        }
        return new BotPromptResolution(global.DefaultPrompt, botKey, modelDisplay, $"{global.Source}#default", BotPromptMatch.GlobalDefault);
    }

    /// <summary>渲染允许的占位符（task/bot/model），其余内容原样保留。</summary>
    public static string Render(string prompt, string? task, string? bot, string? model) {
        var safeTask = task ?? string.Empty;
        var safeBot = NormalizeBotKey(bot);
        var safeModel = NormalizeModelKey(model);
        return PlaceholderPattern.Replace(prompt, match => match.Groups[1].Value switch {
            "task" => safeTask,
            "bot" => safeBot,
            "model" => safeModel,
            _ => match.Value,
        });
    }

    /// <summary>把 agentType 等原始 bot 名归一为 snake_case（如 claudeCodeGuide → claude_code_guide）。</summary>
    public static string NormalizeBotKey(string? raw) {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var trimmed = raw.Trim();
        if (string.Equals(trimmed, DefaultBotKey, StringComparison.OrdinalIgnoreCase)) return DefaultBotKey;
        var builder = new StringBuilder(trimmed.Length + 4);
        var previousWasLowerOrDigit = false;
        foreach (var ch in trimmed) {
            if (char.IsUpper(ch)) {
                if (previousWasLowerOrDigit && builder.Length > 0 && builder[^1] != '_')
                    builder.Append('_');
                builder.Append(char.ToLowerInvariant(ch));
                previousWasLowerOrDigit = false;
            } else if (char.IsLetterOrDigit(ch)) {
                builder.Append(char.ToLowerInvariant(ch));
                previousWasLowerOrDigit = true;
            } else {
                if (builder.Length > 0 && builder[^1] != '_') builder.Append('_');
                previousWasLowerOrDigit = false;
            }
        }
        return builder.ToString().Trim('_');
    }

    /// <summary>模型键归一化：去空白、小写；只做精确匹配，不做模糊模型族猜测。</summary>
    public static string NormalizeModelKey(string? model) => string.IsNullOrWhiteSpace(model) ? string.Empty : model.Trim().ToLowerInvariant();

    /// <summary>模型匹配候选：精确键优先；ID 含 <c>/</c> 时再试最后一段（provider 前缀剥离）。</summary>
    public static IReadOnlyList<string> NormalizeModelCandidates(string? model) {
        var normalized = NormalizeModelKey(model);
        if (normalized.Length == 0) return [];
        var slashIndex = normalized.LastIndexOf('/');
        if (slashIndex < 0 || slashIndex == normalized.Length - 1) return [normalized];
        var tail = normalized[(slashIndex + 1)..];
        return string.Equals(tail, normalized, StringComparison.Ordinal) ? [normalized] : [normalized, tail];
    }

    private static void AddEntry(Dictionary<string, BotPromptEntry> map, BotPromptEntry entry) {
        if (!map.TryAdd(entry.Bot, entry)) {
            throw new InvalidOperationException(
                $"[BOT-PROMPT-DUPLICATE] 存在重复 bot 提示词 '{entry.Bot}'（{entry.Source}）；bot 名必须全局唯一。");
        }
    }

    private static BotPromptEntry Parse(string text, string fileNameHint, string source) {
        var root = SimpleYaml.ParseRoot(text, source);
        var schemaVersion = SimpleYaml.TryGetInt(root, "schema_version", source) ?? 1;
        if (schemaVersion != 1)
            throw SimpleYaml.Fail(source, root, $"字段 'schema_version' 只支持 1，实际为 {schemaVersion}");

        var bot = SimpleYaml.RequireScalar(root, "bot", source);
        if (!IsValidBotKey(bot))
            throw SimpleYaml.Fail(source, root, $"字段 'bot' 非法 '{bot}'，只允许小写字母开头的 snake_case 或 _default");
        if (!string.Equals(bot, fileNameHint, StringComparison.Ordinal))
            throw SimpleYaml.Fail(source, root, $"字段 'bot' ('{bot}') 与文件名 ('{fileNameHint}') 不一致；文件名必须等于 bot");

        var description = SimpleYaml.TryGetScalar(root, "description") ?? string.Empty;
        var defaultPrompt = SimpleYaml.RequireScalar(root, "default", source);
        ValidatePrompt(defaultPrompt, "default", source, root);

        var models = new Dictionary<string, string>(StringComparer.Ordinal);
        var modelsMap = SimpleYaml.TryGetMapping(root, "models", source);
        if (modelsMap is not null) {
            foreach (var pair in SimpleYaml.GetScalarEntries(modelsMap, "models", source)) {
                var normalizedKey = NormalizeModelKey(pair.Key);
                if (normalizedKey.Length == 0)
                    throw SimpleYaml.Fail(source, modelsMap, "models 的模型键不能为空");
                if (!string.Equals(normalizedKey, pair.Key, StringComparison.Ordinal))
                    throw SimpleYaml.Fail(source, modelsMap, $"models 的模型键 '{pair.Key}' 必须为小写（归一后为 '{normalizedKey}'）");
                if (!models.TryAdd(normalizedKey, pair.Value))
                    throw SimpleYaml.Fail(source, modelsMap, $"models 存在重复模型键 '{normalizedKey}'");
                ValidatePrompt(pair.Value, $"models[{normalizedKey}]", source, modelsMap);
            }
        }

        return new BotPromptEntry(bot, description, defaultPrompt, models.ToFrozenDictionary(StringComparer.Ordinal), source);
    }

    private static bool IsValidBotKey(string bot) =>
        string.Equals(bot, DefaultBotKey, StringComparison.Ordinal) || BotKeyPattern.IsMatch(bot);

    private static void ValidatePrompt(string prompt, string field, string source, YamlNode node) {
        if (string.IsNullOrWhiteSpace(prompt))
            throw SimpleYaml.Fail(source, node, $"字段 '{field}' 不能为空");
        foreach (Match match in PlaceholderPattern.Matches(prompt)) {
            if (!AllowedPlaceholders.Contains(match.Groups[1].Value)) {
                throw SimpleYaml.Fail(source, node,
                    $"字段 '{field}' 使用了未声明占位符 '{{{{{match.Groups[1].Value}}}}}'，只允许 task/bot/model");
            }
        }
    }
}