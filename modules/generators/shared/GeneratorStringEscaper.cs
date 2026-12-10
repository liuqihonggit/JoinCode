/// <summary>生成器公共工具 — C# 字符串字面量转义，供各 generator 共享，避免逐项目重复实现。</summary>
internal static class GeneratorStringEscaper {
    internal static string EscapeString(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}