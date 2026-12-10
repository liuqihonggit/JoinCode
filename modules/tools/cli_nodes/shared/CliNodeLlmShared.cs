// LLM 共享逻辑 — CodeLlm / MediaLlm 两个独立 exe 通过 <Compile Include> 链接同一份源码。
namespace JoinCode.CliNode.Llm;

internal static class CliNodeLlmShared {
    /// <summary>宽容解析 LLM 返回的 JSON（去 markdown 代码围栏后 Deserialize）。</summary>
    internal static T? ParseLoose<T>(string text, JsonTypeInfo<T> typeInfo) {
        var cleaned = text.Trim();
        if (cleaned.StartsWith("```")) {
            var nl = cleaned.IndexOf('\n');
            if (nl >= 0) cleaned = cleaned[(nl + 1)..];
            var fence = cleaned.LastIndexOf("```");
            if (fence >= 0) cleaned = cleaned[..fence];
        }
        try { return JsonSerializer.Deserialize(cleaned, typeInfo); }
        catch (JsonException) { return default; }
    }
}