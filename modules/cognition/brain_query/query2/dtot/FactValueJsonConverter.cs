namespace Core.Query.DToT;

/// <summary>
/// <see cref="FactValue"/> 的 JSON 转换器 — 手写读写，不依赖反射（AOT 安全）。
/// </summary>
internal sealed class FactValueJsonConverter : JsonConverter<FactValue> {
    /// <inheritdoc />
    public override FactValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using var document = JsonDocument.ParseValue(ref reader);
        var element = document.RootElement;
        return element.ValueKind switch {
            JsonValueKind.String => FactValue.FromString(element.GetString() ?? string.Empty),
            JsonValueKind.Number => element.TryGetInt32(out var number) ? FactValue.FromInt(number) : FactValue.FromString(element.GetRawText()),
            JsonValueKind.True => FactValue.FromBool(true),
            JsonValueKind.False => FactValue.FromBool(false),
            JsonValueKind.Array => FactValue.FromArray(element.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray()),
            _ => FactValue.FromString(element.GetRawText()),
        };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, FactValue value, JsonSerializerOptions options) {
        switch (value.Kind) {
            case FactKind.String:
                writer.WriteStringValue(value.StringValue);
                break;
            case FactKind.Int:
                writer.WriteNumberValue(value.IntValue);
                break;
            case FactKind.Bool:
                writer.WriteBooleanValue(value.BoolValue);
                break;
            case FactKind.StringArray:
                writer.WriteStartArray();
                foreach (var item in value.Items) {
                    writer.WriteStringValue(item);
                }
                writer.WriteEndArray();
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}
