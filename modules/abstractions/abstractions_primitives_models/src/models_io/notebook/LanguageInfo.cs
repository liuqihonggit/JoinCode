namespace JoinCode.Abstractions.Models.Notebook;

/// <summary>
/// 语言信息
/// </summary>
public sealed record LanguageInfo {
    /// <summary>获取语言名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    /// <summary>获取语言版本。</summary>
    [JsonPropertyName("version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Version { get; init; }

    /// <summary>获取 MIME 类型。</summary>
    [JsonPropertyName("mimetype")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MimeType? MimeType { get; init; }

    /// <summary>获取文件扩展名（不含点；写入 JSON 时保留前导点以兼容 nbformat）。</summary>
    [JsonPropertyName("file_extension")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(DottedFileExtensionJsonConverter))]
    public FileExtension? FileExtension { get; init; }
}

/// <summary>
/// 将文件扩展名按 <c>.py</c> 形式写入 JSON，并兼容读取带点或不带点的值。
/// </summary>
internal sealed class DottedFileExtensionJsonConverter : JsonConverter<FileExtension?> {
    public override bool HandleNull => true;

    public override FileExtension? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType == JsonTokenType.Null)
            return null;
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("file_extension 必须是字符串");
        var value = reader.GetString();
        if (!FileExtension.TryParse(value, out var extension))
            throw new JsonException($"file_extension 非法: {value}");
        return extension;
    }

    public override void Write(Utf8JsonWriter writer, FileExtension? value, JsonSerializerOptions options) {
        if (value is null)
            writer.WriteNullValue();
        else
            writer.WriteStringValue(value.Value.ToDotPrefixed());
    }
}
