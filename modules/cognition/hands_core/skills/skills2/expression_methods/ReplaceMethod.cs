namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 替换方法 — 将目标字符串中指定的子串替换为新子串
/// </summary>
public sealed class ReplaceMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "replace" };

    /// <summary>
    /// 执行字符串替换操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表：第一个参数为要查找的子串，第二个参数为替换后的子串</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>替换后的字符串；参数不足时返回原字符串</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString) {
        if (args.Count >= 2) {
            return target.Replace(elementToString(args[0]), elementToString(args[1]));
        }
        return target;
    }
}
