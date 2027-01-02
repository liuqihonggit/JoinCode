namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 协议模型 JSON 源生成上下文 — AOT 兼容，禁止反射。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true)]
[JsonSerializable(typeof(JccProtocol))]
[JsonSerializable(typeof(string[]))]
public partial class JccProtocolJsonContext : JsonSerializerContext {
}
