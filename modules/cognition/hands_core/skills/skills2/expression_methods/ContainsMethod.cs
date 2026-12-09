namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 包含判断方法 — 判断目标字符串是否包含指定子串
/// </summary>
public sealed class ContainsMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "contains" };

    /// <summary>
    /// 执行包含判断操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表：第一个参数为要查找的子串</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>包含返回 "true"，否则返回 "false"</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString)
        => args.Count >= 1 ? target.Contains(elementToString(args[0])).ToString() : "false";
}
