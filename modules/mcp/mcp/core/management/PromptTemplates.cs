namespace McpToolDispatch;

/// <summary>
/// MCP 提示词模板集合 — 正文与中英文案只存在于 <c>resources/prompts/mcp/*.yml</c>，
/// 本类只按当前语言取块并填充 <c>{{参数}}</c>，不再持有任何提示词文本。
/// </summary>
public static class PromptTemplates {
    private const string BugsName = "mcp_analyze_bugs";
    private const string OptimizeName = "mcp_analyze_optimize";
    private const string SecurityName = "mcp_analyze_security";
    private const string GeneralName = "mcp_analyze_general";

    /// <summary>
    /// 根据分析类型枚举获取对应的提示词
    /// </summary>
    public static string GetAnalysisPrompt(AnalysisType analysisType) {
        var name = analysisType switch {
            AnalysisType.Bugs => BugsName,
            AnalysisType.Optimize => OptimizeName,
            AnalysisType.Security => SecurityName,
            _ => GeneralName,
        };
        return Catalog.GetBlock(name, CurrentLanguage());
    }

    /// <summary>
    /// 根据分析类型字符串获取对应的提示词（向后兼容）
    /// </summary>
    public static string GetAnalysisPrompt(string analysisType) {
        var enumValue = AnalysisTypeExtensions.FromValue(analysisType) ?? AnalysisType.General;
        return GetAnalysisPrompt(enumValue);
    }

    /// <summary>
    /// 构建工作流执行提示词
    /// </summary>
    /// <param name="task">任务描述</param>
    public static string WorkflowExecute(string task) => Render("mcp_workflow_execute", ("task", task));

    /// <summary>
    /// 构建计划创建并执行提示词
    /// </summary>
    /// <param name="prompt">任务描述</param>
    public static string PlanCreateAndExecute(string prompt) => Render("mcp_plan_create_execute", ("task", prompt));

    /// <summary>
    /// 构建代码生成提示词
    /// </summary>
    /// <param name="requirement">需求描述</param>
    public static string GenerateCode(string requirement) => Render("mcp_generate_code", ("requirement", requirement));

    /// <summary>
    /// 构建代码分析提示词
    /// </summary>
    /// <param name="analysisType">分析类型</param>
    /// <param name="analysisPrompt">分析提示</param>
    /// <param name="code">待分析代码</param>
    public static string AnalyzeCode(string analysisType, string analysisPrompt, string code) =>
        Render("mcp_analyze_code",
            ("analysis_type", analysisType),
            ("analysis_prompt", analysisPrompt),
            ("code", code));

    /// <summary>
    /// 构建对话提示词
    /// </summary>
    /// <param name="message">用户消息</param>
    public static string Chat(string message) => Render("mcp_chat", ("message", message));

    private static JoinCode.Abstractions.Utils.PromptResourceCatalog Catalog =>
        JoinCode.Abstractions.Utils.PromptResourceLoader.Default;

    private static string CurrentLanguage() =>
        string.Equals(L.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";

    private static string Render(string name, params (string Name, string Value)[] arguments) {
        var map = new Dictionary<string, string>(arguments.Length, StringComparer.Ordinal);
        foreach (var (key, value) in arguments) {
            map[key] = value ?? string.Empty;
        }
        return Catalog.RenderBlock(name, CurrentLanguage(), map);
    }
}
