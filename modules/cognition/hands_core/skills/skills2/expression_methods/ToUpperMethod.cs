namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 转大写方法 — 将目标字符串转换为全大写形式
/// </summary>
public sealed class ToUpperMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写，支持别名）
    /// </summary>
    public string[] Names => new[] { "toupper", "touppercase" };

    /// <summary>
    /// 执行转大写操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>转换后的全大写字符串</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString)
        => target.ToUpperInvariant();
}
