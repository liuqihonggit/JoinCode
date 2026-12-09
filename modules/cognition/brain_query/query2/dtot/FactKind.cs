namespace Core.Query.DToT;

/// <summary>
/// 事实值类别 — 轻量联合类型，避免 <see cref="object"/> 装箱，AOT 友善（DSG055 §8.2）。
/// </summary>
internal enum FactKind {
    /// <summary>字符串。</summary>
    String,
    /// <summary>整数。</summary>
    Int,
    /// <summary>布尔。</summary>
    Bool,
    /// <summary>字符串数组。</summary>
    StringArray,
}
