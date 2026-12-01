
namespace Core.Prompts.Sections;

/// <summary>
/// 版本信息部分 - 应用版本和构建信息
/// </summary>
[PromptSection(Name = "version_info", IsDynamic = true)]
public static class VersionInfoSection {
    /// <summary>
    /// 获取版本信息部分的内容。
    /// </summary>
    /// <returns>版本信息文本；未设置版本时返回 <c>null</c>。</returns>
    public static string? GetContent() {
        var version = PromptConfigSnapshot.Current.Version;
        var buildTime = PromptConfigSnapshot.Current.BuildTime;
        if (string.IsNullOrWhiteSpace(version)) {
            return null;
        }

        var result = new System.Text.StringBuilder();
        result.AppendLine(SectionResources.Block("version_info", "title"));
        result.AppendLine(SectionResources.RenderBlock("version_info", "version_line", ("version", version)));

        if (!string.IsNullOrWhiteSpace(buildTime)) {
            result.AppendLine(SectionResources.RenderBlock("version_info", "build_time_line", ("build_time", buildTime)));
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// 创建版本信息提示词部分。
    /// </summary>
    /// <returns>动态系统提示词部分。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("version_info", GetContent);
}