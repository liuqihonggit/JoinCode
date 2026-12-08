namespace JoinCode.Rg;

/// <summary>搜索约束（rg 匹配相关参数）。</summary>
internal sealed record RgSearchSpec(
    string Pattern,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string>? Globs,
    string? FileType,
    string? TypeNot,
    bool CaseInsensitive,
    bool SmartCase,
    bool WordRegexp,
    bool OnlyMatching,
    string? Replace,
    bool Multiline,
    bool FixedStrings,
    bool Hidden,
    bool NoIgnore,
    bool InvertMatch,
    bool LineRegexp);

/// <summary>输出与限制约束（rg 输出/分页相关参数）。</summary>
internal sealed record RgOutputSpec(
    bool Json,
    bool LineNumbers,
    int? Before,
    int? After,
    int? Context,
    int? HeadLimit,
    int? Offset,
    int TimeoutSeconds,
    SearchOutputMode OutputMode,
    string? Sort,
    int? MaxCount,
    int? Threads,
    long? MaxFilesize,
    bool ListFiles,
    bool TypeList,
    bool Stream);

/// <summary>搜索查询参数（搜索约束 + 输出约束）。</summary>
internal sealed record RgQuery(RgSearchSpec Search, RgOutputSpec Output);

/// <summary>单文件搜索结果</summary>
internal sealed record RgFileResult(string FilePath, int MatchCount, IReadOnlyList<string>? ContentLines);

/// <summary>搜索结果</summary>
internal sealed record RgOutcome(
    IReadOnlyList<RgFileResult> Results,
    int TotalMatches,
    int? AppliedLimit,
    int? AppliedOffset,
    bool Success,
    string? Error) {
    /// <summary>构造搜索成功结果，自动汇总所有文件的匹配总数。</summary>
    public static RgOutcome Ok(IReadOnlyList<RgFileResult> results, int? limit, int? offset)
        => new(results, results.Sum(r => r.MatchCount), limit, offset, true, null);

    /// <summary>构造空结果（无匹配文件），表示搜索成功但未命中。</summary>
    public static RgOutcome Empty()
        => new(Array.Empty<RgFileResult>(), 0, null, null, true, null);

    /// <summary>构造搜索失败结果，携带错误信息。</summary>
    public static RgOutcome Failure(string error)
        => new(Array.Empty<RgFileResult>(), 0, null, null, false, error);
}

internal sealed record RgOptions(
    RgSearchSpec Search,
    RgOutputSpec Output,
    bool StdinPathInferred = false);
