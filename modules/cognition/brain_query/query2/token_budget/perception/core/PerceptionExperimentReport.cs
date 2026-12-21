namespace Core.Query.Perception;

/// <summary>单变体报表数据（内部 DTO，NativeAOT JSON 上下文使用）。</summary>
internal sealed class PerceptionVariantReportData {
    /// <summary>变体 ID。</summary>
    public string Variant { get; init; } = string.Empty;
    /// <summary>纳入该变体的去重会话数。</summary>
    public int Sessions { get; set; }
    /// <summary>分组事件数。</summary>
    public int Assignments { get; set; }
    /// <summary>曝光事件数（status=exposed）。</summary>
    public int Exposed { get; set; }
    /// <summary>被抑制曝光数（status=suppressed）。</summary>
    public int Suppressed { get; set; }
    /// <summary>按决策状态聚合计数。</summary>
    public Dictionary<string, int> Decisions { get; init; } = new(StringComparer.Ordinal);
    /// <summary>按执行状态聚合计数。</summary>
    public Dictionary<string, int> Executions { get; init; } = new(StringComparer.Ordinal);
    /// <summary>按选中选项聚合计数。</summary>
    public Dictionary<string, int> OptionChoices { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>实验报表数据（内部 DTO）。</summary>
internal sealed class PerceptionExperimentReportData {
    /// <summary>实验 ID。</summary>
    public string ExperimentId { get; init; } = string.Empty;
    /// <summary>去重会话总数。</summary>
    public int TotalSessions { get; init; }
    /// <summary>该实验台账记录总数。</summary>
    public int TotalEntries { get; init; }
    /// <summary>各变体指标（按变体 ID 排序）。</summary>
    public List<PerceptionVariantReportData> Variants { get; init; } = [];
}

/// <summary>实验报表 NativeAOT JSON 上下文。</summary>
[JsonSerializable(typeof(PerceptionExperimentReportData))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class PerceptionExperimentReportJsonContext : JsonSerializerContext;

/// <summary>
/// 感知 A/B 实验报表（DSG078）— 从台账根目录聚合 assignment/exposure/decision/execution；
/// 同一 sessionId 归入其分组变体，报表只读，不改写任何台账。
/// </summary>
public static class PerceptionExperimentReport {
    /// <summary>输出 JSON 报表。</summary>
    /// <param name="ledgerDirectory">台账根目录。</param>
    /// <param name="experimentId">实验 ID。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <returns>JSON 文本。</returns>
    public static string BuildJson(string ledgerDirectory, string experimentId, IFileSystem fileSystem) {
        var data = Build(ledgerDirectory, experimentId, fileSystem);
        return RelaxedJsonSerializer.Serialize(data, PerceptionExperimentReportJsonContext.Default);
    }

    /// <summary>输出紧凑文本报表（每变体一行指标）。</summary>
    /// <param name="ledgerDirectory">台账根目录。</param>
    /// <param name="experimentId">实验 ID。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <returns>文本报表。</returns>
    public static string BuildText(string ledgerDirectory, string experimentId, IFileSystem fileSystem) {
        var data = Build(ledgerDirectory, experimentId, fileSystem);
        var lines = new List<string> {
            $"实验 {data.ExperimentId}：会话 {data.TotalSessions}，台账 {data.TotalEntries}",
        };
        foreach (var variant in data.Variants) {
            lines.Add(
                $"变体 {variant.Variant}：会话 {variant.Sessions}，分组 {variant.Assignments}，曝光 {variant.Exposed}，抑制 {variant.Suppressed}"
                + $"；决策(选择={Read(variant.Decisions, "chosen")}, 忽略={Read(variant.Decisions, "ignored")}, 拒绝={Read(variant.Decisions, "declined")}, 未决策={Read(variant.Decisions, "no-decision")}, 非法={Read(variant.Decisions, "invalid")})"
                + $"；执行(成功={Read(variant.Executions, "succeeded")}, 失败={Read(variant.Executions, "failed")}, 未观察={Read(variant.Executions, "not-observed")}, 未执行={Read(variant.Executions, "not-executed")})");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static PerceptionExperimentReportData Build(string ledgerDirectory, string experimentId, IFileSystem fileSystem) {
        var entries = PerceptionLedger.ReadAll(ledgerDirectory, fileSystem)
            .Where(entry => string.Equals(entry.ExperimentId, experimentId, StringComparison.Ordinal))
            .ToList();
        var sessionVariants = ResolveSessionVariants(entries);
        var variants = new Dictionary<string, PerceptionVariantReportData>(StringComparer.Ordinal);
        foreach (var (sessionId, variant) in sessionVariants) {
            var report = EnsureVariant(variants, variant);
            report.Sessions++;
        }
        foreach (var entry in entries) {
            if (!sessionVariants.TryGetValue(entry.SessionId, out var variant)) continue;
            Accumulate(EnsureVariant(variants, variant), entry);
        }
        return new PerceptionExperimentReportData {
            ExperimentId = experimentId,
            TotalSessions = sessionVariants.Count,
            TotalEntries = entries.Count,
            Variants = variants.Values.OrderBy(static item => item.Variant, StringComparer.Ordinal).ToList(),
        };
    }

    private static Dictionary<string, string> ResolveSessionVariants(IReadOnlyList<PerceptionLedgerEntry> entries) {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries) {
            if (string.IsNullOrEmpty(entry.SessionId) || string.IsNullOrEmpty(entry.Variant)) continue;
            result.TryAdd(entry.SessionId, entry.Variant);
        }
        return result;
    }

    private static PerceptionVariantReportData EnsureVariant(
        Dictionary<string, PerceptionVariantReportData> variants, string variant) {
        if (variants.TryGetValue(variant, out var existing)) return existing;
        var created = new PerceptionVariantReportData { Variant = variant };
        variants[variant] = created;
        return created;
    }

    private static void Accumulate(PerceptionVariantReportData report, PerceptionLedgerEntry entry) {
        if (string.Equals(entry.Type, PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Assignment), StringComparison.Ordinal)) {
            report.Assignments++;
        } else if (string.Equals(entry.Type, PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Exposure), StringComparison.Ordinal)) {
            if (string.Equals(entry.Status, "exposed", StringComparison.Ordinal)) report.Exposed++;
            else if (string.Equals(entry.Status, "suppressed", StringComparison.Ordinal)) report.Suppressed++;
        } else if (string.Equals(entry.Type, PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Decision), StringComparison.Ordinal)) {
            Increment(report.Decisions, entry.Status);
            if (string.Equals(entry.Status, "chosen", StringComparison.Ordinal) && !string.IsNullOrEmpty(entry.OptionId))
                Increment(report.OptionChoices, entry.OptionId);
        } else if (string.Equals(entry.Type, PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Execution), StringComparison.Ordinal)) {
            Increment(report.Executions, entry.Status);
        }
    }

    private static void Increment(Dictionary<string, int> map, string key) {
        if (string.IsNullOrEmpty(key)) return;
        map.TryGetValue(key, out var current);
        map[key] = current + 1;
    }

    private static int Read(Dictionary<string, int> map, string key) =>
        map.TryGetValue(key, out var value) ? value : 0;
}