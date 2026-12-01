namespace Core.Query.DToT;

/// <summary>D-ToT 状态快照的源码生成 JSON 上下文（AOT：禁止反射绑定）。</summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true)]
[JsonSerializable(typeof(DToTStateSnapshot))]
internal partial class DToTJsonContext : JsonSerializerContext;
