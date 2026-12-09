namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 子字符串方法 — 从目标字符串中截取指定位置的子串
/// </summary>
public sealed class SubstringMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "substring" };

    /// <summary>
    /// 执行子字符串截取操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表：第一个参数为起始索引，第二个参数为长度（可选）</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>截取到的子字符串；参数无效时返回原字符串</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString) {
        if (args.Count >= 1 && int.TryParse(elementToString(args[0]), out var startIndex)) {
            var length = args.Count >= 2 && int.TryParse(elementToString(args[1]), out var len) ? len : target.Length - startIndex;
            if (startIndex >= 0 && startIndex < target.Length) {
                length = Math.Min(length, target.Length - startIndex);
                return target.Substring(startIndex, length);
            }
        }
        return target;
    }
}
