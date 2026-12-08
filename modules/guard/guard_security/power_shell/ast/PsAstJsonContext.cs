namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS AST JSON 序列化上下文 — AOT 安全
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(PsAstResultDto))]
internal sealed partial class PsAstJsonContext : JsonSerializerContext;
