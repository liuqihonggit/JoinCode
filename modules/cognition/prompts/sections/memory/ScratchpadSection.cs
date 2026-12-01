
namespace Core.Prompts.Sections;

/// <summary>
/// Scratchpad部分 - 临时文件目录说明
/// </summary>
[PromptSection(Name = "scratchpad", IsDynamic = true)]
public static class ScratchpadSection {
    /// <summary>
    /// 获取 scratchpad 部分内容；临时工作区说明，未配置时返回 null。
    /// </summary>
    public static string? GetContent() {
        var scratchpadPath = PromptConfigSnapshot.Current.ScratchpadPath;
        if (string.IsNullOrWhiteSpace(scratchpadPath)) {
            return null;
        }

        return SectionResources.Render("scratchpad", ("path", scratchpadPath));
    }

    /// <summary>
    /// 创建 scratchpad 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("scratchpad", GetContent);
}