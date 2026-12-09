namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 分割方法 — 按指定分隔符分割目标字符串并以逗号空格连接
/// </summary>
public sealed class SplitMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "split" };

    /// <summary>
    /// 执行分割操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表：第一个参数为分隔符</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>分割后以逗号空格连接的字符串；参数不足时返回原字符串</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString) {
        if (args.Count >= 1) {
            var separator = elementToString(args[0]);
            var parts = target.Split(separator);
            return string.Join(", ", parts);
        }
        return target;
    }
}
