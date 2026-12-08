namespace JoinCode.Rg;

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
