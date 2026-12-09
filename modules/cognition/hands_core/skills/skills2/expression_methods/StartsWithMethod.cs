namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 起始判断方法 — 判断目标字符串是否以指定子串开头
/// </summary>
public sealed class StartsWithMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "startswith" };

    /// <summary>
    /// 执行起始判断操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表：第一个参数为要匹配的前缀子串</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>以指定子串开头返回 "true"，否则返回 "false"</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString)
        => args.Count >= 1 ? target.StartsWith(elementToString(args[0])).ToString() : "false";
}
