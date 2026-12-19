

namespace McpToolDispatch;

/// <summary>
/// 折叠分类类型
/// </summary>
public enum CollapseCategory {
    /// <summary>
    /// 不折叠
    /// </summary>
    [EnumValue("none")] None,

    /// <summary>
    /// 短文本
    /// </summary>
    [EnumValue("shortText")] ShortText,

    /// <summary>
    /// 长文本
    /// </summary>
    [EnumValue("longText")] LongText,

    /// <summary>
    /// 代码块
    /// </summary>
    [EnumValue("codeBlock")] CodeBlock,

    /// <summary>
    /// JSON 数据
    /// </summary>
    [EnumValue("jsonData")] JsonData,

    /// <summary>
    /// 列表数据
    /// </summary>
    [EnumValue("listData")] ListData,

    /// <summary>
    /// 表格数据
    /// </summary>
    [EnumValue("tableData")] TableData,

    /// <summary>
    /// 错误信息
    /// </summary>
    [EnumValue("error")] Error,

    /// <summary>
    /// 二进制数据
    /// </summary>
    [EnumValue("binaryData")] BinaryData,

    /// <summary>
    /// 图像数据
    /// </summary>
    [EnumValue("imageData")] ImageData
}

/// <summary>
/// 折叠分类结果
/// </summary>
public sealed record CollapseClassification(
    CollapseCategory Category,
    bool ShouldCollapse,
    int Priority,
    string? CollapseTitle = null,
    string? PreviewText = null);

/// <summary>
/// MCP 结果折叠分类器 - 根据内容类型和长度决定是否需要折叠显示
/// </summary>
public static class McpResultCollapseClassifier {
    /// <summary>
    /// 对 MCP 工具调用结果进行分类
    /// </summary>
    public static CollapseClassification Classify(ToolResult result) {
        if (result == null) {
            return NoneOrFallback();
        }

        var allText = string.Join("", result.Content
            .Where(c => c.Type == ToolContentType.Text)
            .Select(c => c.Text ?? ""));
        return Evaluate(new CollapseClassifierContext(CollapseInputKind.Result, result, allText, null, null));
    }

    /// <summary>
    /// 对文本内容进行分类
    /// </summary>
    public static CollapseClassification ClassifyText(string? text) {
        if (string.IsNullOrEmpty(text)) {
            return NoneOrFallback();
        }

        return Evaluate(new CollapseClassifierContext(CollapseInputKind.Text, null, text, null, null));
    }

    private static CollapseClassification Evaluate(CollapseClassifierContext context) {
        var data = CollapseClassifierData.Default;
        foreach (var id in data.Chain) {
            if (!CollapseClassifierRules.ById.TryGetValue(id, out var rule)) continue;
            if (rule.TryClassify(context, data, out var classification)) {
                return classification;
            }
        }
        return NoneOrFallback();
    }

    private static CollapseClassification NoneOrFallback() {
        var data = CollapseClassifierData.Default;
        return new CollapseClassification(CollapseCategory.None, false, data.PriorityOf("none"));
    }

    /// <summary>
    /// 对二进制数据进行分类
    /// </summary>
    public static CollapseClassification ClassifyBinary(byte[] data, string? mimeType = null) {
        return Evaluate(new CollapseClassifierContext(CollapseInputKind.Binary, null, null, data, mimeType));
    }

    /// <summary>
    /// 批量分类多个结果
    /// </summary>
    public static Dictionary<string, CollapseClassification> ClassifyBatch(
        Dictionary<string, ToolResult> results) {
        return results.ToDictionary(
            kvp => kvp.Key,
            kvp => Classify(kvp.Value));
    }

    internal static bool IsJsonData(string text) {
        text = text.Trim();

        if ((text.StartsWith('{') && text.EndsWith('}')) ||
            (text.StartsWith('[') && text.EndsWith(']'))) {
            try {
                using var doc = JsonDocument.Parse(text);
                return true;
            } catch {
                return false;
            }
        }

        return false;
    }

    internal static string GetPreviewText(string text, int maxLength) {
        if (string.IsNullOrEmpty(text))
            return "";

        // 使用 StringBuilder 避免多次字符串分配
        using var pooled = StringBuilderPool.Rent();
        var builder = pooled.Builder;

        var lineCount = 0;
        var textSpan = text.AsSpan();
        var start = 0;

        // 手动遍历行，避免 Split 分配
        for (var i = 0; i <= textSpan.Length && lineCount < 3; i++) {
            if (i != textSpan.Length && textSpan[i] != '\n') continue;

            var lineSpan = textSpan.Slice(start, i - start).Trim();
            start = i + 1;

            if (lineSpan.IsEmpty) continue;

            if (builder.Length > 0) builder.Append(' ');
            builder.Append(lineSpan);
            lineCount++;
        }

        if (builder.Length > maxLength) {
            builder.Length = maxLength - 3;
            builder.Append("...");
        }

        return builder.ToString();
    }

    internal static string FormatBytes(long bytes) {
        const long KB = 1024;
        const long MB = KB * 1024;
        const long GB = MB * 1024;

        return bytes switch {
            >= GB => $"{bytes / (double)GB:F2} GB",
            >= MB => $"{bytes / (double)MB:F2} MB",
            >= KB => $"{bytes / (double)KB:F2} KB",
            _ => $"{bytes} B"
        };
    }

}

/// <summary>
/// 折叠分类器扩展方法
/// </summary>
public static class CollapseClassifierExtensions {
    /// <summary>
    /// 获取折叠建议
    /// </summary>
    public static string GetCollapseRecommendation(this CollapseClassification classification) {
        if (!classification.ShouldCollapse) {
            return "无需折叠";
        }

        return classification.Category switch {
            CollapseCategory.LongText => "建议折叠长文本内容",
            CollapseCategory.CodeBlock => "建议折叠代码块",
            CollapseCategory.JsonData => "建议折叠 JSON 数据",
            CollapseCategory.ListData => "建议折叠列表数据",
            CollapseCategory.TableData => "建议折叠表格数据",
            CollapseCategory.Error => "错误信息已折叠",
            CollapseCategory.BinaryData => "二进制数据已折叠",
            CollapseCategory.ImageData => "图像数据已折叠",
            _ => "建议折叠"
        };
    }

    /// <summary>
    /// 获取优先级描述
    /// </summary>
    public static string GetPriorityDescription(this CollapseClassification classification) {
        return classification.Priority switch {
            >= 90 => "极高",
            >= 70 => "高",
            >= 50 => "中",
            >= 30 => "低",
            _ => "极低"
        };
    }
}