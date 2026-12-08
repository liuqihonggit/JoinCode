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
