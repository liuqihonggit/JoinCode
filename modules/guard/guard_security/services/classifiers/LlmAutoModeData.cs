namespace Core.Security.Services;

/// <summary>
/// LLM 自动模式分类规则数据 — 从内嵌 <c>resources/guard/llm_auto_mode.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class LlmAutoModeData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.llm_auto_mode.yml";

    private static readonly Lazy<LlmAutoModeData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private LlmAutoModeData(FrozenSet<char> commandSeparators, string[] operationSummaryKeys) {
        CommandSeparators = commandSeparators;
        OperationSummaryKeys = operationSummaryKeys;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static LlmAutoModeData Default => SharedLazy.Value;

    /// <summary>命令分隔符集合。</summary>
    internal FrozenSet<char> CommandSeparators { get; }

    /// <summary>判定摘要字段（保持 yml 声明顺序）。</summary>
    internal string[] OperationSummaryKeys { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static LlmAutoModeData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);

        var separatorValues = SimpleYaml.GetScalarList(root, "command_separators", source);
        if (separatorValues.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'command_separators'（不允许为空）");
        }

        var separators = new HashSet<char>();
        foreach (var value in separatorValues) {
            if (value.Length != 1) {
                throw SimpleYaml.Fail(source, root, $"'command_separators' 元素 '{value}' 必须是单个字符");
            }
            if (!separators.Add(value[0])) {
                throw SimpleYaml.Fail(source, root, $"'command_separators' 元素 '{value}' 重复");
            }
        }

        var keyValues = SimpleYaml.GetScalarList(root, "operation_summary_keys", source);
        if (keyValues.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'operation_summary_keys'（不允许为空）");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in keyValues) {
            if (!keys.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'operation_summary_keys' 元素 '{value}' 重复");
            }
        }

        return new LlmAutoModeData(separators.ToFrozenSet(), [.. keyValues]);
    }

    private static LlmAutoModeData Load() {
        var assembly = typeof(LlmAutoModeData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
