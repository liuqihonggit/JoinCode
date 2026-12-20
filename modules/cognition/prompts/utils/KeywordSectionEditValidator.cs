namespace Core.Prompts.Utils;

/// <summary>
/// 关键词配置文件编辑校验器 — 限制只能编辑 keyword-sections.yml，防止后台 Agent 误改其他文件
/// 复用 SettingsEditValidator 模式：路径限制 + 格式校验 + 增量保护
/// </summary>
public static class KeywordSectionEditValidator {
    private const string TargetFileName = "keyword-sections.yml";

    /// <summary>
    /// 校验编辑操作是否合法
    /// </summary>
    /// <param name="filePath">被编辑文件路径</param>
    /// <param name="originalContent">编辑前内容</param>
    /// <param name="updatedContent">编辑后内容</param>
    /// <returns>null 表示合法，非 null 为错误消息</returns>
    public static string? ValidateEdit(string filePath, string originalContent, string updatedContent) {
        if (!IsKeywordSectionsPath(filePath))
            return $"关键词维护Agent只能编辑 {TargetFileName}，禁止修改其他文件";

        if (string.IsNullOrWhiteSpace(updatedContent))
            return "禁止清空 keyword-sections.yml";

        DynamicKeywordConfig? afterConfig;
        try {
            // 用户可见格式是 YAML（DSG070）；先转 JSON 中间表示再按既有 DTO 校验
            afterConfig = ParseConfig(updatedContent);
        } catch (Exception ex) when (ex is JsonException or InvalidOperationException or YamlDotNet.Core.YamlException) {
            return $"keyword-sections.yml 格式非法: {ex.Message}";
        }

        if (!string.IsNullOrWhiteSpace(originalContent)) {
            DynamicKeywordConfig? beforeConfig;
            try {
                beforeConfig = ParseConfig(originalContent);
            } catch (Exception ex) when (ex is JsonException or InvalidOperationException or YamlDotNet.Core.YamlException) {
                // 旧内容本身无法解析时不阻止修复（只校验新内容可读）
                _ = ex;
                beforeConfig = null;
            }
            if (beforeConfig is not null && afterConfig is not null && afterConfig.Sections.Count < beforeConfig.Sections.Count)
                return "禁止删除已有 Section，只能追加关键词或新增 Section";
        }

        return null;
    }

    private static DynamicKeywordConfig? ParseConfig(string content) {
        var json = JoinCode.Abstractions.Tools.ConfigTextFormat.ToJson(TargetFileName, content);
        return RelaxedJsonSerializer.Deserialize(json, DynamicKeywordConfigJsonContext.Default.DynamicKeywordConfig);
    }

    /// <summary>
    /// 判断路径是否为 keyword-sections.yml
    /// </summary>
    public static bool IsKeywordSectionsPath(string filePath) {
        if (string.IsNullOrEmpty(filePath))
            return false;

        var normalized = filePath.Replace('/', '\\');
        return normalized.EndsWith($"\\{TargetFileName}", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith($"/{TargetFileName}", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(filePath).Equals(TargetFileName, StringComparison.OrdinalIgnoreCase);
    }
}