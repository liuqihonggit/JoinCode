namespace JoinCode.Rg;

/// <summary>rg --json 单条匹配结果 DTO</summary>
public sealed record RgJsonMatch(string File, int Count, List<string>? Lines);

/// <summary>rg --json 完整结果 DTO</summary>
public sealed record RgJsonResult(List<RgJsonMatch> Matches, int TotalMatches, int FileCount);

/// <summary>rg --json 输出信封</summary>
public sealed record RgJsonEnvelope(bool Ok, RgJsonResult? Data, string SchemaVersion = "1");

[JsonSerializable(typeof(RgJsonEnvelope))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class RgJsonContext : JsonSerializerContext {
    private static readonly Lazy<RgJsonContext> s_safe = new(() => {
        var defaultContext = Default ?? throw new InvalidOperationException("[RgJsonContext] 源生成上下文 Default 未初始化");
        return new RgJsonContext(
            new JsonSerializerOptions(defaultContext.Options) {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                TypeInfoResolver = defaultContext
            });
    });

    /// <summary>带 UnsafeRelaxedJsonEscaping 的上下文 — 不转义中文等非 ASCII 字符</summary>
    public static RgJsonContext Safe => s_safe.Value;

    /// <summary>
    /// 把 UnsafeRelaxedJsonEscaping 转义的 HTML 敏感字符 \uXXXX 还原为原始字符。
    /// 委托 RelaxedJsonSerializer.UnescapeHtmlChars，rg/gh 统一实现。
    /// </summary>
    public static string UnescapeHtmlChars(string json) => RelaxedJsonSerializer.UnescapeHtmlChars(json);
}
