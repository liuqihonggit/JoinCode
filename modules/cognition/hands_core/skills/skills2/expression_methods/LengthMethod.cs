namespace Core.Skills.ExpressionMethods;

/// <summary>
/// 长度方法 — 获取目标字符串的字符长度
/// </summary>
public sealed class LengthMethod : IExpressionMethod {
    /// <summary>
    /// 方法名列表（小写）
    /// </summary>
    public string[] Names => new[] { "length" };

    /// <summary>
    /// 执行获取长度操作
    /// </summary>
    /// <param name="target">目标字符串</param>
    /// <param name="args">参数列表</param>
    /// <param name="elementToString">将 JsonElement 转为字符串的辅助方法</param>
    /// <returns>目标字符串的长度</returns>
    public string Execute(string target, List<JsonElement> args, Func<JsonElement, string> elementToString)
        => target.Length.ToString();
}
