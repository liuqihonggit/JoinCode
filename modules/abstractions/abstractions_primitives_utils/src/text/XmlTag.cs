namespace JoinCode.Abstractions.Utils.Text;

/// <summary>
/// XML 风格边界标签辅助 — 统一属性转义与成对标签包裹，用于区分系统指令、外部数据与工具输出。
/// </summary>
public static class XmlTag {
    /// <summary>转义 XML 属性值中的保留字符。</summary>
    /// <param name="value">原始属性值。</param>
    /// <returns>可安全放入双引号属性的转义文本。</returns>
    public static string EscapeAttribute(string? value) =>
        System.Security.SecurityElement.Escape(value ?? string.Empty) ?? string.Empty;

    /// <summary>用带可选属性的成对标签包裹原始内容；内容不转义以保留原始数据。</summary>
    /// <param name="tag">标签名。</param>
    /// <param name="content">标签内原始内容。</param>
    /// <param name="attributes">可选属性，值为 <c>null</c> 时省略该属性。</param>
    /// <returns>包裹后的文本。</returns>
    public static string Wrap(string tag, string content, params (string Name, string? Value)[] attributes) {
        var opening = new System.Text.StringBuilder(tag.Length + 16);
        opening.Append('<').Append(tag);
        foreach (var (name, value) in attributes) {
            if (value is null) continue;
            opening.Append(' ').Append(name).Append("=\"").Append(EscapeAttribute(value)).Append('"');
        }
        opening.Append('>');
        return string.Concat(opening.ToString(), content, "</", tag, ">");
    }
}