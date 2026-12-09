namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 转小写方法 — 将目标字符串转换为全小写形式
/// </summary>
public sealed class ToLowerMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写，支持别名）
    /// </summary>
    public string[] Names => new[] { "tolower", "tolowercase" };

    /// <summary>
    /// 执行转小写操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>转换后的全小写字符串</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString)
        => target.ToLowerInvariant();
}
