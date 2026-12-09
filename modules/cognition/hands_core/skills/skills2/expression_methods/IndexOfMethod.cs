namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 查找索引方法 — 查找指定子串在目标字符串中首次出现的索引
/// </summary>
public sealed class IndexOfMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "indexof" };

    /// <summary>
    /// 执行查找索引操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表：第一个参数为要查找的子串</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>子串首次出现的索引；未找到返回 "-1"；参数不足也返回 "-1"</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString)
        => args.Count >= 1 ? target.IndexOf(elementToString(args[0]), StringComparison.Ordinal).ToString() : "-1";
}
