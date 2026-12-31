namespace Core.Tests.Hooks.Events;

/// <summary>
/// HookInput.ToolName 值对象契约 — JSON 裸字符串往返、null 保留、非法/空工具名经工厂边界解析为 null。
/// </summary>
public sealed class HookInputToolNameSerializationTests {
    [Fact]
    public void Serialize_ToolName_RoundTripsAsBareString() {
        var input = new HookInput {
            Event = HookEvent.PreToolUse,
            ToolName = ToolName.Parse("Bash"),
            Payload = new Dictionary<string, JsonElement>()
        };

        var json = JsonSerializer.Serialize(input, HooksJsonContext.Default.HookInput);

        Assert.Contains("\"toolName\": \"Bash\"", json);

        var restored = JsonSerializer.Deserialize(json, HooksJsonContext.Default.HookInput);
        restored.Should().NotBeNull();
        restored!.ToolName.Should().Be(ToolName.Parse("Bash"));
    }

    [Fact]
    public void Serialize_NullToolName_RemainsNullOnRoundTrip() {
        var input = new HookInput {
            Event = HookEvent.SessionStart,
            Payload = new Dictionary<string, JsonElement>()
        };

        var json = JsonSerializer.Serialize(input, HooksJsonContext.Default.HookInput);

        var restored = JsonSerializer.Deserialize(json, HooksJsonContext.Default.HookInput);
        restored.Should().NotBeNull();
        restored!.ToolName.Should().BeNull();
    }

    [Fact]
    public void Factory_EmptyOrIllegalToolName_ResolvesToNullToolName() {
        var fromEmpty = HookInputFactory.ForToolUse(HookEvent.PreToolUse, "", ToolUseId.From("tu-1"), new Dictionary<string, JsonElement>());
        fromEmpty.ToolName.Should().BeNull();

        var fromIllegal = HookInputFactory.ForPermissionRequest("非法 工具名", ToolUseId.From("tu-2"), new Dictionary<string, JsonElement>());
        fromIllegal.ToolName.Should().BeNull();
    }
}
