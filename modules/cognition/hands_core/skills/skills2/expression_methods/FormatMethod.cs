namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 格式化方法 — 使用目标字符串作为格式模板，按参数进行字符串格式化
/// </summary>
public sealed class FormatMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "format" };

    /// <summary>
    /// 执行字符串格式化操作
    /// </summary>
    /// <param name="target">作为格式模板的目标字符串</param>
    /// <param name="args">参数列表：用于填充格式占位符的参数</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>格式化后的字符串；格式化失败或参数不足时返回原字符串</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString) {
        if (args.Count >= 1) {
            try {
                return string.Format(CultureInfo.InvariantCulture, target, args.Select(elementToString).Cast<object>().ToArray());
            } catch {
                return target;
            }
        }
        return target;
    }
}
