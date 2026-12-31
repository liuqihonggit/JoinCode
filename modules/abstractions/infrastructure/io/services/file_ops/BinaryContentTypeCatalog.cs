namespace Infrastructure.IO.Services.FileOps;

/// <summary>
/// 二进制Content-Type检测边界适配器 — 复用 <see cref="MimeType"/> 的参数剥离/归一化规则
/// 白名单排除法：排除text/*、json、xml、js、form-urlencoded，其余视为二进制
/// 所有消费方必须委托本类
/// </summary>
public static class BinaryContentTypeCatalog {
    /// <summary>
    /// 判断Content-Type是否为二进制类型 — 大小写不敏感
    /// </summary>
    /// <param name="contentType">Content-Type 字符串，可包含 charset 参数。</param>
    /// <returns>二进制类型返回 true，文本类型或空返回 false。</returns>
    public static bool IsBinaryContentType(string? contentType) {
        if (!MimeType.TryParse(contentType, out var mime))
            return false;

        if (mime.TopLevel == "text")
            return false;

        var value = mime.Value;
        if (value.EndsWith("+json", StringComparison.Ordinal) || value == "application/json")
            return false;
        if (value.EndsWith("+xml", StringComparison.Ordinal) || value == "application/xml")
            return false;
        if (value.StartsWith("application/javascript", StringComparison.Ordinal))
            return false;
        if (value == "application/x-www-form-urlencoded")
            return false;

        return true;
    }
}
