namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 去除首尾空白方法 — 移除目标字符串首尾的空白字符
/// </summary>
public sealed class TrimMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "trim" };

    /// <summary>
    /// 执行去除首尾空白操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>去除首尾空白后的字符串</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString)
        => target.Trim();
}
