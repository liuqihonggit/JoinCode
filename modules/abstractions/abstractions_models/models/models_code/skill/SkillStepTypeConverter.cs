namespace JoinCode.Abstractions.Models.Skill;

/// <summary>
/// SkillStepType 的 AOT 兼容 JSON 转换器 — 使用源码生成器生成的 FromValue/ToValue
/// </summary>
public sealed class SkillStepTypeConverter : JsonConverter<SkillStepType> {
    public override SkillStepType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        var stringValue = reader.GetString();
        if (stringValue is null)
            throw new JsonException("SkillStepType value cannot be null");

        var result = SkillStepTypeExtensions.FromValue(stringValue);
        if (result is null)
            throw new JsonException($"Unknown SkillStepType value: {stringValue}");

        return result.Value;
    }

    public override void Write(Utf8JsonWriter writer, SkillStepType value, JsonSerializerOptions options) {
        writer.WriteStringValue(value.ToValue());
    }
}
