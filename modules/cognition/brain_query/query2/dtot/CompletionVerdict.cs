namespace Core.Query.DToT;

/// <summary>完成度判定。</summary>
internal enum CompletionVerdict {
    /// <summary>代码中不存在实现。</summary>
    Absent,
    /// <summary>部分实现（代码或测试缺一）。</summary>
    Partial,
    /// <summary>代码与测试都存在。</summary>
    Fully,
}
