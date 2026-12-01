namespace Core.Planning;

/// <summary>
/// 计划执行提示词 — 独立 LLM 调用的 system prompt
/// 消费者：PlanService
/// </summary>
[PromptTemplate(Name = "plan_execution", Category = PromptTemplateCategory.Plan, Description = "计划执行系统提示词模板", HasParameters = true)]
public static class PlanPrompts {
    /// <summary>
    /// 动态构建计划执行系统提示词
    /// </summary>
    /// <remarks>
    /// 静态正文来自 <c>resources/prompts/templates/plan/plan_execution.yml</c>，
    /// 可用工具清单由 C# 按可见工具分类动态拼装后注入。
    /// </remarks>
    public static string BuildPlanExecutionSystemPrompt(IReadOnlyDictionary<string, List<ToolCategoryEntry>> visibleToolCategories) {
        var toolSection = new StringBuilder(1024);

        foreach (var category in visibleToolCategories.OrderBy(t => t.Key)) {
            toolSection.AppendLine();
            toolSection.AppendLine($"【{GetCategoryDisplayName(category.Key)}】");
            foreach (var tool in category.Value.OrderBy(t => t.Name)) {
                toolSection.AppendLine($"- {category.Key}.{tool.Name}: {tool.Description}");
            }
        }

        return PromptResourceLoader.Default.Render("plan_execution", new Dictionary<string, string> {
            ["tool_categories"] = toolSection.ToString(),
        });
    }

    private static string GetCategoryDisplayName(string category) {
        return category switch {
            "code_generation" => "代码生成",
            "code_analysis" => "代码分析",
            "code_execution" => "代码执行",
            _ => category
        };
    }
}