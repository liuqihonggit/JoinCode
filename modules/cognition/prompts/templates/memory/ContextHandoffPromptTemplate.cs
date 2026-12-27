namespace Core.Prompts.Templates.Memory;

/// <summary>
/// 上下文交接文档提示词模板（DSG082）— 正文来自 <c>resources/prompts/templates/memory/context_handoff.yml</c>。
/// </summary>
public static class ContextHandoffPromptTemplate {
    private const string ResourceName = "context_handoff";

    /// <summary>
    /// 获取交接文档提示词 — 要求模型按 8 个固定字段输出结构化交接文档。
    /// </summary>
    /// <returns>交接文档提示词全文。</returns>
    public static string GetHandoffPrompt() =>
        PromptResourceLoader.Default.GetBlock(ResourceName, "prompt");
}
