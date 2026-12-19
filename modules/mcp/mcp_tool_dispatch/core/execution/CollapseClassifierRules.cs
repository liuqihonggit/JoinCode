namespace McpToolDispatch;

/// <summary>折叠分类输入种类。</summary>
internal enum CollapseInputKind {
    /// <summary>工具结果。</summary>
    Result,
    /// <summary>纯文本。</summary>
    Text,
    /// <summary>二进制数据。</summary>
    Binary
}

/// <summary>折叠分类规则上下文。</summary>
internal sealed class CollapseClassifierContext {
    /// <summary>构造上下文并预计算长度与行数。</summary>
    /// <param name="kind">输入种类。</param>
    /// <param name="result">工具结果（Result 种类）。</param>
    /// <param name="rawText">原始文本。</param>
    /// <param name="binary">二进制数据（Binary 种类）。</param>
    /// <param name="mimeType">MIME 类型。</param>
    public CollapseClassifierContext(CollapseInputKind kind, ToolResult? result, string? rawText, byte[]? binary, string? mimeType) {
        Kind = kind;
        Result = result;
        RawText = rawText ?? "";
        Binary = binary;
        MimeType = mimeType;
        var trimmed = RawText.Trim();
        TrimmedText = trimmed;
        Length = trimmed.Length;
        LineCount = trimmed.Length == 0 ? 0 : StringTruncator.CountLines(trimmed.AsSpan());
    }

    /// <summary>输入种类。</summary>
    public CollapseInputKind Kind { get; }
    /// <summary>工具结果。</summary>
    public ToolResult? Result { get; }
    /// <summary>原始文本。</summary>
    public string RawText { get; }
    /// <summary>去除首尾空白后的文本。</summary>
    public string TrimmedText { get; }
    /// <summary>二进制数据。</summary>
    public byte[]? Binary { get; }
    /// <summary>MIME 类型。</summary>
    public string? MimeType { get; }
    /// <summary>修剪后文本长度。</summary>
    public int Length { get; }
    /// <summary>修剪后文本行数。</summary>
    public int LineCount { get; }
}

/// <summary>折叠分类规则 — 有序链上的一个具名判定节点。</summary>
internal interface ICollapseClassifierRule {
    /// <summary>规则 id（与 YAML 链对应）。</summary>
    string Id { get; }

    /// <summary>尝试产出分类结果。</summary>
    /// <param name="context">规则上下文。</param>
    /// <param name="data">分类器配置。</param>
    /// <param name="classification">命中时的分类结果。</param>
    bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification);
}

/// <summary>规则 id 到规则实例的固定映射。</summary>
internal static class CollapseClassifierRules {
    internal static readonly FrozenDictionary<string, ICollapseClassifierRule> ById = new ICollapseClassifierRule[] {
        new ErrorCollapseRule(),
        new ImageCollapseRule(),
        new BinaryCollapseRule(),
        new JsonCollapseRule(),
        new CodeBlockCollapseRule(),
        new TableCollapseRule(),
        new ListCollapseRule(),
        new LongTextCollapseRule(),
        new ShortTextCollapseRule(),
        new NoneCollapseRule()
    }.ToFrozenDictionary(rule => rule.Id, StringComparer.Ordinal);

    internal static string Fill(string template, params (string Key, string Value)[] replacements) {
        var result = template;
        foreach (var (key, value) in replacements) {
            result = result.Replace(key, value, StringComparison.Ordinal);
        }
        return result;
    }
}

/// <summary>error 规则 — 工具错误结果优先分类。</summary>
internal sealed class ErrorCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => CollapseCategory.Error.ToValue();

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind != CollapseInputKind.Result || context.Result is not { IsError: true }) {
            classification = null;
            return false;
        }
        var length = context.RawText.Length;
        classification = new CollapseClassification(
            CollapseCategory.Error,
            length > data.Thresholds.ShortText,
            data.PriorityOf("error"),
            data.Templates.ErrorTitle,
            McpResultCollapseClassifier.GetPreviewText(context.RawText, data.Thresholds.PreviewTextShort));
        return true;
    }
}

/// <summary>image 规则 — 图像 MIME 二进制数据。</summary>
internal sealed class ImageCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "image";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind != CollapseInputKind.Binary || string.IsNullOrEmpty(context.MimeType)
            || !context.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) {
            classification = null;
            return false;
        }
        var size = context.Binary?.Length ?? 0;
        var sizeText = McpResultCollapseClassifier.FormatBytes(size);
        var templates = data.Templates;
        classification = new CollapseClassification(
            CollapseCategory.ImageData,
            size > data.Thresholds.ImageCollapseMaxBytes,
            data.PriorityOf("image"),
            CollapseClassifierRules.Fill(templates.ImageTitle, ("{size}", sizeText)),
            CollapseClassifierRules.Fill(templates.ImagePreview, ("{mime}", context.MimeType), ("{size}", sizeText)));
        return true;
    }
}

/// <summary>binary 规则 — 非图像二进制数据始终折叠。</summary>
internal sealed class BinaryCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "binary";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind != CollapseInputKind.Binary) {
            classification = null;
            return false;
        }
        var sizeText = McpResultCollapseClassifier.FormatBytes(context.Binary?.Length ?? 0);
        var templates = data.Templates;
        classification = new CollapseClassification(
            CollapseCategory.BinaryData,
            true,
            data.PriorityOf("binary"),
            CollapseClassifierRules.Fill(templates.BinaryTitle, ("{size}", sizeText)),
            CollapseClassifierRules.Fill(templates.BinaryPreview, ("{size}", sizeText)));
        return true;
    }
}

/// <summary>json 规则 — JSON 结构化文本。</summary>
internal sealed class JsonCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "json";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind == CollapseInputKind.Binary || context.Length == 0 || !McpResultCollapseClassifier.IsJsonData(context.TrimmedText)) {
            classification = null;
            return false;
        }
        classification = new CollapseClassification(
            CollapseCategory.JsonData,
            context.Length > data.Thresholds.ShortText || context.LineCount > data.Thresholds.ListItem,
            data.PriorityOf("json"),
            data.Templates.JsonTitle,
            McpResultCollapseClassifier.GetPreviewText(context.TrimmedText, data.Thresholds.PreviewTextShort));
        return true;
    }
}

/// <summary>code-block 规则 — 代码块占文本比例达标。</summary>
internal sealed class CodeBlockCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "code-block";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind == CollapseInputKind.Binary || context.Length == 0) {
            classification = null;
            return false;
        }
        var match = data.CodeBlockRegex.Match(context.TrimmedText);
        if (!match.Success || match.Length <= context.Length * data.Thresholds.CodeBlockMinRatio) {
            classification = null;
            return false;
        }
        var codeLines = StringTruncator.CountLines(match.Value.AsSpan());
        classification = new CollapseClassification(
            CollapseCategory.CodeBlock,
            codeLines > data.Thresholds.ListItem || match.Length > data.Thresholds.CodeBlockCollapse,
            data.PriorityOf("code_block"),
            data.Templates.CodeBlockTitle,
            McpResultCollapseClassifier.GetPreviewText(match.Value, data.Thresholds.PreviewTextShort));
        return true;
    }
}

/// <summary>table 规则 — Markdown 表格文本。</summary>
internal sealed class TableCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "table";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind == CollapseInputKind.Binary || context.Length == 0) {
            classification = null;
            return false;
        }
        var matches = data.TableRegex.Matches(context.TrimmedText);
        if (matches.Count == 0) {
            classification = null;
            return false;
        }
        var tableRows = StringTruncator.CountLines(matches[0].Value.AsSpan());
        classification = new CollapseClassification(
            CollapseCategory.TableData,
            tableRows > data.Thresholds.ListItem,
            data.PriorityOf("table"),
            data.Templates.TableTitle,
            McpResultCollapseClassifier.GetPreviewText(context.TrimmedText, data.Thresholds.PreviewTextShort));
        return true;
    }
}

/// <summary>list 规则 — 列表项数量达到阈值。</summary>
internal sealed class ListCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "list";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind == CollapseInputKind.Binary || context.Length == 0) {
            classification = null;
            return false;
        }
        var matches = data.ListRegex.Matches(context.TrimmedText);
        if (matches.Count < data.Thresholds.ListItem) {
            classification = null;
            return false;
        }
        classification = new CollapseClassification(
            CollapseCategory.ListData,
            matches.Count > data.Thresholds.ListItem || context.LineCount > data.Thresholds.LineCount,
            data.PriorityOf("list"),
            CollapseClassifierRules.Fill(data.Templates.ListTitle, ("{count}", matches.Count.ToString(CultureInfo.InvariantCulture))),
            McpResultCollapseClassifier.GetPreviewText(context.TrimmedText, data.Thresholds.PreviewTextShort));
        return true;
    }
}

/// <summary>long-text 规则 — 超长文本折叠。</summary>
internal sealed class LongTextCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "long-text";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind == CollapseInputKind.Binary || context.Length == 0
            || (context.Length <= data.Thresholds.LongText && context.LineCount <= data.Thresholds.LineCount)) {
            classification = null;
            return false;
        }
        classification = new CollapseClassification(
            CollapseCategory.LongText,
            true,
            data.PriorityOf("long_text"),
            CollapseClassifierRules.Fill(
                data.Templates.LongTextTitle,
                ("{length}", context.Length.ToString(CultureInfo.InvariantCulture)),
                ("{lineCount}", context.LineCount.ToString(CultureInfo.InvariantCulture))),
            McpResultCollapseClassifier.GetPreviewText(context.TrimmedText, data.Thresholds.PreviewTextMedium));
        return true;
    }
}

/// <summary>short-text 规则 — 普通短文本与中等长度文本。</summary>
internal sealed class ShortTextCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => "short-text";

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        if (context.Kind == CollapseInputKind.Binary || context.Length == 0) {
            classification = null;
            return false;
        }
        var isShort = context.Length <= data.Thresholds.ShortText && context.LineCount <= data.Thresholds.ShortTextMaxLines;
        classification = new CollapseClassification(
            CollapseCategory.ShortText,
            false,
            data.PriorityOf(isShort ? "short_text" : "short_text_medium"));
        return true;
    }
}

/// <summary>none 规则 — 兜底不折叠（空文本等）。</summary>
internal sealed class NoneCollapseRule : ICollapseClassifierRule {
    /// <inheritdoc/>
    public string Id => CollapseCategory.None.ToValue();

    /// <inheritdoc/>
    public bool TryClassify(CollapseClassifierContext context, CollapseClassifierData data, [NotNullWhen(true)] out CollapseClassification? classification) {
        classification = new CollapseClassification(CollapseCategory.None, false, data.PriorityOf("none"));
        return true;
    }
}