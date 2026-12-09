namespace Core.Query.DToT;

/// <summary>谓词运算符 — 全量固定枚举，不扩展（DSG055 §8.2）。</summary>
internal enum PredicateOp {
    /// <summary>相等。</summary>
    Eq,
    /// <summary>不等。</summary>
    Ne,
    /// <summary>大于（整数）。</summary>
    Gt,
    /// <summary>大于等于（整数）。</summary>
    Gte,
    /// <summary>小于（整数）。</summary>
    Lt,
    /// <summary>小于等于（整数）。</summary>
    Lte,
    /// <summary>属于集合。</summary>
    In,
    /// <summary>不属于集合。</summary>
    NotIn,
    /// <summary>为空。</summary>
    IsEmpty,
    /// <summary>非空。</summary>
    NotEmpty,
    /// <summary>存在。</summary>
    Exists,
    /// <summary>不存在。</summary>
    NotExists,
}
