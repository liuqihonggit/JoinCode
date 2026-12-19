namespace Core.Security.Services;

/// <summary>
/// LLM 自动模式分类规则数据 — 从内嵌 <c>resources/guard/llm_auto_mode.yml</c> 读取。
/// <para>规则、判定系统提示词与分类提示词模板改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class LlmAutoModeData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.llm_auto_mode.yml";

    private const string ToolPlaceholder = "{{TOOL}}";
    private const string OperationPlaceholder = "{{OPERATION}}";
    private const string OpenUntrustedTag = "<untrusted_data>";
    private const string CloseUntrustedTag = "</untrusted_data>";

    private static readonly Lazy<LlmAutoModeData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private LlmAutoModeData(FrozenSet<char> commandSeparators, string[] operationSummaryKeys, string judgeSystemPrompt, string classificationPromptTemplate) {
        CommandSeparators = commandSeparators;
        OperationSummaryKeys = operationSummaryKeys;
        JudgeSystemPrompt = judgeSystemPrompt;
        ClassificationPromptTemplate = classificationPromptTemplate;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static LlmAutoModeData Default => SharedLazy.Value;

    /// <summary>命令分隔符集合。</summary>
    internal FrozenSet<char> CommandSeparators { get; }

    /// <summary>判定摘要字段（保持 yml 声明顺序）。</summary>
    internal string[] OperationSummaryKeys { get; }

    /// <summary>判定用系统提示词。</summary>
    internal string JudgeSystemPrompt { get; }

    /// <summary>分类用户提示词模板（含 &lt;untrusted_data&gt; 边界与占位符）。</summary>
    internal string ClassificationPromptTemplate { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static LlmAutoModeData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);

        var separators = ParseSeparators(root, source);
        var keys = ParseSummaryKeys(root, source);
        var judgePrompt = SimpleYaml.RequireScalar(root, "judge_system_prompt", source);
        if (string.IsNullOrWhiteSpace(judgePrompt)) {
            throw SimpleYaml.Fail(source, root, "'judge_system_prompt' 不允许为空");
        }
        var template = SimpleYaml.RequireScalar(root, "classification_prompt_template", source);
        ValidateTemplate(template, source, root);
        return new LlmAutoModeData(separators.ToFrozenSet(), keys, judgePrompt, template);
    }

    /// <summary>单次扫描替换模板占位符，替换值不会被再次展开。</summary>
    /// <param name="escapedTool">已转义的工具名。</param>
    /// <param name="escapedOperation">已转义的操作文本。</param>
    /// <returns>渲染后的用户提示词。</returns>
    internal string RenderClassificationPrompt(string escapedTool, string escapedOperation) {
        var template = ClassificationPromptTemplate;
        var builder = new StringBuilder(template.Length + escapedTool.Length + escapedOperation.Length);
        for (var i = 0; i < template.Length;) {
            if (template.AsSpan(i).StartsWith(ToolPlaceholder, StringComparison.Ordinal)) {
                builder.Append(escapedTool);
                i += ToolPlaceholder.Length;
            } else if (template.AsSpan(i).StartsWith(OperationPlaceholder, StringComparison.Ordinal)) {
                builder.Append(escapedOperation);
                i += OperationPlaceholder.Length;
            } else {
                builder.Append(template[i]);
                i++;
            }
        }
        return builder.ToString();
    }

    private static FrozenSet<char> ParseSeparators(YamlMappingNode root, string source) {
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
        return separators.ToFrozenSet();
    }

    private static string[] ParseSummaryKeys(YamlMappingNode root, string source) {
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
        return [.. keyValues];
    }

    private static void ValidateTemplate(string template, string source, YamlNode root) {
        if (string.IsNullOrWhiteSpace(template)) {
            throw SimpleYaml.Fail(source, root, "'classification_prompt_template' 不允许为空");
        }
        if (!template.Contains(OpenUntrustedTag, StringComparison.Ordinal) || !template.Contains(CloseUntrustedTag, StringComparison.Ordinal)) {
            throw SimpleYaml.Fail(source, root, "'classification_prompt_template' 必须包含 <untrusted_data> 与 </untrusted_data> 边界");
        }
        var toolCount = CountOccurrences(template, ToolPlaceholder);
        var operationCount = CountOccurrences(template, OperationPlaceholder);
        if (toolCount != 1 || operationCount != 1) {
            throw SimpleYaml.Fail(source, root, $"'classification_prompt_template' 必须各包含一次 {ToolPlaceholder} 与 {OperationPlaceholder}");
        }
        ValidatePlaceholderNames(template, source, root);
    }

    private static void ValidatePlaceholderNames(string template, string source, YamlNode root) {
        for (var i = 0; i < template.Length - 1; i++) {
            if (template[i] != '{' || template[i + 1] != '{') continue;
            if (template.AsSpan(i).StartsWith(ToolPlaceholder, StringComparison.Ordinal)) {
                i += ToolPlaceholder.Length - 1;
                continue;
            }
            if (template.AsSpan(i).StartsWith(OperationPlaceholder, StringComparison.Ordinal)) {
                i += OperationPlaceholder.Length - 1;
                continue;
            }
            throw SimpleYaml.Fail(source, root, "'classification_prompt_template' 包含未知占位符");
        }
    }

    private static int CountOccurrences(string text, string token) {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0) {
            count++;
            index += token.Length;
        }
        return count;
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