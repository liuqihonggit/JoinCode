namespace JoinCode.Abstractions.Utils;

/// <summary>
/// JSON 修复管道 — 从 ToolCallRepairService 提取的单一职责小类
/// <para>职责: 多阶段 JSON 字符串修复(BOM/分号/引号/换行/逗号/key/value/转义/浮点/十六进制/截断)</para>
/// </summary>
internal static class JsonRepairPipeline {
    /// <summary>
    /// 修复 LLM 生成的非法 JSON — 多阶段管道修复
    /// <para>阶段: BOM剥离→分号剥离→外层引号剥离→快速解析→逐项修复→截断修复→shell剥引号修复</para>
    /// </summary>
    public static ToolCallRepairResult RepairJson(string? rawJson) {
        if (string.IsNullOrWhiteSpace(rawJson))
            return new ToolCallRepairResult { Success = true, RepairedJson = "{}" };

        var json = StripBom(rawJson.Trim());
        json = JsonStructureRepair.StripTrailingSemicolon(json);
        json = JsonStructureRepair.StripOuterQuotes(json);

        if (TryParseJson(json, out _))
            return new ToolCallRepairResult { Success = true, RepairedJson = json };

        var hints = new List<string>();
        var repaired = json;

        repaired = JsonQuoteRepair.FixRawNewlines(repaired, hints);
        repaired = JsonStructureRepair.RemoveTrailingCommas(repaired, hints);
        repaired = JsonUnquotedRepair.FixUnquotedKeys(repaired, hints);
        repaired = JsonNumberRepair.FixNamedFloatingPointLiterals(repaired, hints);
        repaired = JsonUnquotedRepair.FixUnquotedValues(repaired, hints);
        repaired = JsonQuoteRepair.FixSingleQuotedStrings(repaired, hints);
        repaired = JsonQuoteRepair.FixEscapeSequences(repaired, hints);
        repaired = JsonNumberRepair.FixHexAndLeadingZeroNumbers(repaired, hints);

        if (TryParseJson(repaired, out _))
            return new ToolCallRepairResult {
                Success = true,
                RepairedJson = repaired,
                RepairHint = hints.Count > 0 ? string.Join("; ", hints) : null
            };

        repaired = JsonStructureRepair.RepairTruncatedJson(repaired, hints);

        if (TryParseJson(repaired, out _))
            return new ToolCallRepairResult {
                Success = true,
                RepairedJson = repaired,
                RepairHint = hints.Count > 0 ? string.Join("; ", hints) : null
            };

        var shellStripped = JsonStructureRepair.RepairShellStrippedSingleKey(json, hints);
        if (shellStripped is not null && TryParseJson(shellStripped, out _))
            return new ToolCallRepairResult {
                Success = true,
                RepairedJson = shellStripped,
                RepairHint = hints.Count > 0 ? string.Join("; ", hints) : null
            };

        return new ToolCallRepairResult {
            Success = false,
            RepairedJson = repaired,
            RepairHint = $"JSON repair failed. Original: {TruncateForHint(rawJson)}"
        };
    }


    private static bool TryParseJson(string json, out JsonDocument? doc) {
        try {
            doc = JsonDocument.Parse(json);
            return true;
        } catch (JsonException) {
            doc = null;
            return false;
        }
    }

    /// <summary>
    /// 剥离 UTF-8/UTF-16 BOM 头
    /// </summary>
    private static string StripBom(string input) {
        var span = input.AsSpan();
        while (span.Length > 0 && (span[0] == '\uFEFF' || span[0] == '\uFFFE' || span[0] == '\u0000'))
            span = span[1..];

        return span.ToString();
    }
















    private static string TruncateForHint(string text, int maxLength = 200) {
        if (text.Length <= maxLength) return text;
        return $"{text[..(maxLength / 2)]}...{text[^(maxLength / 2)..]}";
    }

    // 兼容委派：历史测试（test/unit/abs.core.tests）直接调用这些修复零件；实现已迁至独立类。
    internal static string StripOuterQuotes(string json) => JsonStructureRepair.StripOuterQuotes(json);
    internal static string FixUnquotedKeys(string json, List<string> hints) => JsonUnquotedRepair.FixUnquotedKeys(json, hints);
    internal static string FixUnquotedValues(string json, List<string> hints) => JsonUnquotedRepair.FixUnquotedValues(json, hints);
    internal static void AppendQuotedValue(StringBuilder sb, string s, int start, int end) => JsonUnquotedRepair.AppendQuotedValue(sb, s, start, end);
    internal static bool ShouldQuoteValueStart(char c, string json, int i) => JsonUnquotedRepair.ShouldQuoteValueStart(c, json, i);
}