namespace Core.Prompts.Templates.System;

/// <summary>
/// 基准对比调研提示词模板 — 四问深度法。
/// 每项差异/bug 调研前必答四问：专家隐性实践/原始素材清单/具体方法与工具/独立验证来源。
/// 深度优先于广度：追溯到原始规范源头 + 独立验证，而非扩大调研域数。
/// </summary>
/// <remarks>
/// 消费者：主代理派发调研子代理（Task subagent_type=explore）时程序化引用本模板。
/// 关联：AGENTS.md「基准对比工作流」章节、TASK072 提示词模板文档。
/// </remarks>
[PromptTemplate(Name = "baseline_survey", Category = PromptTemplateCategory.System, Description = "基准对比调研提示词模板（四问深度法）— 追溯原始规范 + 独立验证", HasParameters = true)]
public static class BaselineSurveyPromptTemplate {
    /// <summary>
    /// 获取基准对比调研提示词（四问深度版）。
    /// </summary>
    /// <param name="domain">调研域（如"键序列解析"/"渲染管线"）。</param>
    /// <param name="problem">具体问题（如"CSI 泛化边界扫描"/"宽字符折行"）。</param>
    /// <param name="csharpPath">C# 侧源码路径。</param>
    /// <param name="baselinePath">基准侧源码路径。</param>
    /// <param name="originalSpec">原始规范引用（如"ECMA-48 §5.4"/"Unicode UAX #11"），必填。</param>
    /// <param name="returnLineLimit">返回体行数上限，超出落盘只返摘要。</param>
    /// <returns>四问深度法调研提示词。</returns>
    /// <remarks>正文来自 <c>resources/prompts/templates/system/baseline_survey.yml</c>。</remarks>
    public static string GetSurveyPrompt(
        string domain,
        string problem,
        string csharpPath,
        string baselinePath,
        string originalSpec,
        int returnLineLimit) {
        return PromptResourceLoader.Default.Render("baseline_survey", new Dictionary<string, string> {
            ["domain"] = domain,
            ["problem"] = problem,
            ["csharp_path"] = csharpPath,
            ["baseline_path"] = baselinePath,
            ["original_spec"] = originalSpec,
            ["return_line_limit"] = returnLineLimit.ToString(CultureInfo.InvariantCulture),
        });
    }
}
