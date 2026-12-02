namespace Core.Security.DangerClassification;

/// <summary>
/// 危险命令目录数据 — 从内嵌 <c>resources/guard/danger_commands.yml</c> 读取命令名/风险类型/危险等级/说明。
/// <para>
/// 规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。
/// 重复命令名、未知风险类型/危险等级、缺少必填字段都在启动时直接失败，避免带着半张表进入运行期。
/// </para>
/// </summary>
public sealed class DangerCommandData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.danger_commands.yml";

    private const string RootKey = "commands";

    private static readonly Lazy<DangerCommandData> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private DangerCommandData(FrozenDictionary<string, DangerousCommandCatalog.CommandEntry> commands) => Commands = commands;

    /// <summary>内嵌默认数据。</summary>
    public static DangerCommandData Default => SharedLazy.Value;

    /// <summary>命令名 → 条目（大小写不敏感）。</summary>
    public FrozenDictionary<string, DangerousCommandCatalog.CommandEntry> Commands { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    public static DangerCommandData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var sequence = SimpleYaml.TryGetSequence(root, RootKey, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{RootKey}'");

        var entries = new Dictionary<string, DangerousCommandCatalog.CommandEntry>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var child in sequence.Children) {
            index++;
            if (child is not YamlMappingNode map) {
                throw SimpleYaml.Fail(source, child, $"'{RootKey}' 第 {index} 个元素必须是映射");
            }

            var name = SimpleYaml.RequireScalar(map, "name", source);
            var description = SimpleYaml.RequireScalar(map, "description", source);
            var risk = ParseEnum<CommandRisk>(SimpleYaml.RequireScalar(map, "risk", source), "risk", source, map);
            var level = ParseEnum<CommandDangerLevel>(SimpleYaml.RequireScalar(map, "level", source), "level", source, map);

            if (!entries.TryAdd(name, new DangerousCommandCatalog.CommandEntry(name, risk, level, description))) {
                throw SimpleYaml.Fail(source, map, $"命令名 '{name}' 重复");
            }
        }

        if (entries.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"'{RootKey}' 不能为空");
        }

        return new DangerCommandData(entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>把 yml 的 snake_case 枚举名解析为强类型枚举，未知值直接失败。</summary>
    private static TEnum ParseEnum<TEnum>(string value, string field, string source, YamlNode node)
        where TEnum : struct, Enum {
        var token = value.Replace("_", string.Empty);
        if (token.Length == 0 || char.IsDigit(token[0]) ||
            !Enum.TryParse<TEnum>(token, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)) {
            throw SimpleYaml.Fail(source, node, $"字段 '{field}' 取值非法：'{value}'");
        }
        return parsed;
    }

    private static DangerCommandData Load() {
        var assembly = typeof(DangerCommandData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.DangerClassification.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
