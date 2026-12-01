
namespace Core.Prompts.Templates.Memory;

/// <summary>
/// MagicDocs 提示词模板 - 用于更新 Magic Doc 文档
/// </summary>
[PromptTemplate(Name = "magic_docs", Category = PromptTemplateCategory.Memory, Description = "Magic Doc 文档更新提示词模板", HasParameters = true)]
public static class MagicDocsPromptTemplate {
    /// <summary>
    /// 获取更新提示词模板
    /// </summary>
    /// <remarks>
    /// 正文来自 <c>resources/prompts/templates/memory/magic_docs.yml</c>；
    /// 文档特定说明作为 <c>custom_instructions</c> 块存在，未提供时不插入。
    /// </remarks>
    public static string GetUpdatePromptTemplate(string docPath, string docContents, string docTitle, string? customInstructions = null) {
        var catalog = PromptResourceLoader.Default;
        var customInstructionsSection = string.IsNullOrWhiteSpace(customInstructions)
            ? string.Empty
            : catalog.RenderBlock("magic_docs", "custom_instructions", new Dictionary<string, string> {
                ["custom_instructions"] = customInstructions,
            });

        return catalog.Render("magic_docs", new Dictionary<string, string> {
            ["doc_path"] = docPath,
            ["doc_contents"] = docContents,
            ["doc_title"] = docTitle,
            ["file_edit_tool"] = FileToolNameEnumConstants.FileEdit,
            ["custom_instructions_section"] = customInstructionsSection,
        });
    }

    /// <summary>
    /// 构建 Magic Docs 更新提示词
    /// </summary>
    public static string BuildMagicDocsUpdatePrompt(
        string docContents,
        string docPath,
        string docTitle,
        string? instructions = null) {
        return GetUpdatePromptTemplate(docPath, docContents, docTitle, instructions);
    }
}