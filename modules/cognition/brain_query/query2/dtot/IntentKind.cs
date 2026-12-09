namespace Core.Query.DToT;

/// <summary>用户意图分类（S3 三分支）。</summary>
internal enum IntentKind {
    /// <summary>未判定/解析失败。</summary>
    Unknown,
    /// <summary>了解现状。</summary>
    Purpose,
    /// <summary>报告缺陷。</summary>
    Defect,
    /// <summary>需求变更。</summary>
    RequirementChange,
}
