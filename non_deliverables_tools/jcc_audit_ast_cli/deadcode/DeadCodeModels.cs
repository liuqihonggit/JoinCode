namespace JccAuditCli;

/// <summary>
/// 死代码判定三态常量。
/// </summary>
public static class DeadCodeVerdicts {
    /// <summary>确定不可达。</summary>
    public const string Dead = "dead";
    /// <summary>仅测试可达。</summary>
    public const string TestOnly = "test-only";
    /// <summary>契约或动态存疑。</summary>
    public const string Uncertain = "uncertain";
    /// <summary>受保护（不进入输出）。</summary>
    public const string Protected = "protected";
}

/// <summary>
/// 死代码报告。
/// </summary>
public sealed record DeadCodeReport {
    /// <summary>获取报告 schema 版本。</summary>
    public int SchemaVersion { get; init; } = 1;
    /// <summary>获取分析模式（audit / analyze）。</summary>
    public string Mode { get; init; } = string.Empty;
    /// <summary>获取目标路径。</summary>
    public string TargetPath { get; init; } = string.Empty;
    /// <summary>获取生成时间（UTC）。</summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    /// <summary>获取参与分析的项目数。</summary>
    public int TotalProjects { get; init; }
    /// <summary>获取汇总计数。</summary>
    public DeadCodeSummary Summary { get; init; } = new();
    /// <summary>获取分阶段耗时（毫秒）。</summary>
    public DeadCodeTimings TimingsMs { get; init; } = new();
    /// <summary>获取发现列表。</summary>
    public List<DeadCodeFinding> Findings { get; init; } = [];
}

/// <summary>
/// 死代码报告汇总计数。
/// </summary>
public sealed record DeadCodeSummary {
    /// <summary>获取发现总数。</summary>
    public int Total { get; init; }
    /// <summary>获取确定不可达数。</summary>
    public int Dead { get; init; }
    /// <summary>获取仅测试可达数。</summary>
    public int TestOnly { get; init; }
    /// <summary>获取存疑数。</summary>
    public int Uncertain { get; init; }
    /// <summary>获取受保护数。</summary>
    public int Protected { get; init; }
}

/// <summary>
/// 分阶段计时（毫秒）。
/// </summary>
public sealed record DeadCodeTimings {
    /// <summary>获取加载项目耗时。</summary>
    public double LoadMs { get; init; }
    /// <summary>获取语法预筛与语义抽取耗时。</summary>
    public double ParseMs { get; init; }
    /// <summary>获取建图耗时。</summary>
    public double GraphMs { get; init; }
    /// <summary>获取可达性计算耗时。</summary>
    public double ReachabilityMs { get; init; }
    /// <summary>获取报告写出耗时。</summary>
    public double ReportMs { get; init; }
    /// <summary>获取总耗时。</summary>
    public double TotalMs { get; init; }
}

/// <summary>
/// 单条死代码发现。
/// </summary>
public sealed record DeadCodeFinding {
    /// <summary>获取符号标识（DocumentationCommentId 或全名）。</summary>
    public string Symbol { get; init; } = string.Empty;
    /// <summary>获取显示名。</summary>
    public string DisplayName { get; init; } = string.Empty;
    /// <summary>获取符号种类（method / type / property ...）。</summary>
    public string Kind { get; init; } = string.Empty;
    /// <summary>获取判定（dead / test-only / uncertain）。</summary>
    public string Verdict { get; init; } = DeadCodeVerdicts.Uncertain;
    /// <summary>获取判定原因。</summary>
    public string Reason { get; init; } = string.Empty;
    /// <summary>获取保护根符号键。</summary>
    public string? Root { get; init; }
    /// <summary>获取根到符号的路径（根 → … → 符号）。</summary>
    public string[]? Path { get; init; }
    /// <summary>获取所属项目。</summary>
    public string Project { get; init; } = string.Empty;
    /// <summary>获取源文件路径。</summary>
    public string FilePath { get; init; } = string.Empty;
    /// <summary>获取源文件行号。</summary>
    public int Line { get; init; }
}

/// <summary>
/// 死代码报告 JSON 序列化上下文（源生成）。
/// </summary>
[JsonSerializable(typeof(DeadCodeReport))]
[JsonSerializable(typeof(DeadCodeSummary))]
[JsonSerializable(typeof(DeadCodeTimings))]
[JsonSerializable(typeof(DeadCodeFinding))]
[JsonSerializable(typeof(List<DeadCodeFinding>))]
[JsonSerializable(typeof(DeadCodeExplainResult))]
public sealed partial class DeadCodeJsonContext : JsonSerializerContext;