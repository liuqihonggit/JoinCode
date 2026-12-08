namespace JoinCode.Rg;

/// <summary>搜索查询参数（搜索约束 + 输出约束）。</summary>
internal sealed record RgQuery(RgSearchSpec Search, RgOutputSpec Output);
