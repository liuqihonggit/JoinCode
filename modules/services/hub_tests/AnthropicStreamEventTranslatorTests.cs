namespace Hub.Tests;

public class AnthropicStreamEventTranslatorTests {
    private static JsonDocument ParseChunk(string? chunk) {
        if (chunk is null) throw new InvalidOperationException("预期产生翻译后的 chunk，实际为 null");
        return JsonDocument.Parse(chunk);
    }

    [Fact]
    public void Translate_TextStream_YieldsRoleContentFinishAndUsage() {
        var translator = new AnthropicStreamEventTranslator();

        using var start = ParseChunk(translator.Translate(
            """{"type":"message_start","message":{"id":"msg_1","model":"claude-x","usage":{"input_tokens":10,"output_tokens":1}}}"""));
        start.RootElement.GetProperty("id").GetString().Should().Be("msg_1");
        start.RootElement.GetProperty("object").GetString().Should().Be("chat.completion.chunk");
        start.RootElement.GetProperty("choices")[0].GetProperty("delta").GetProperty("role").GetString().Should().Be("assistant");

        using var delta = ParseChunk(translator.Translate(
            """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hel"}}"""));
        delta.RootElement.GetProperty("choices")[0].GetProperty("delta").GetProperty("content").GetString().Should().Be("Hel");

        using var finish = ParseChunk(translator.Translate(
            """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":5}}"""));
        var choice = finish.RootElement.GetProperty("choices")[0];
        choice.GetProperty("finish_reason").GetString().Should().Be("stop");
        var usage = finish.RootElement.GetProperty("usage");
        usage.GetProperty("prompt_tokens").GetInt32().Should().Be(10);
        usage.GetProperty("completion_tokens").GetInt32().Should().Be(5);

        translator.Translate("""{"type":"message_stop"}""").Should().BeNull();
        translator.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public void Translate_ToolUseStream_EmitsToolCallFragments() {
        var translator = new AnthropicStreamEventTranslator();
        translator.Translate(
            """{"type":"message_start","message":{"id":"msg_2","model":"claude-x","usage":{"input_tokens":3,"output_tokens":1}}}""");

        using var blockStart = ParseChunk(translator.Translate(
            """{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"toolu_1","name":"Read"}}"""));
        var startedToolCall = blockStart.RootElement.GetProperty("choices")[0].GetProperty("delta").GetProperty("tool_calls")[0];
        startedToolCall.GetProperty("index").GetInt32().Should().Be(1);
        startedToolCall.GetProperty("id").GetString().Should().Be("toolu_1");
        startedToolCall.GetProperty("function").GetProperty("name").GetString().Should().Be("Read");

        using var argsDelta = ParseChunk(translator.Translate(
            """{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"path\":"}}"""));
        var argumentsDelta = argsDelta.RootElement.GetProperty("choices")[0].GetProperty("delta").GetProperty("tool_calls")[0];
        argumentsDelta.GetProperty("index").GetInt32().Should().Be(1);
        argumentsDelta.GetProperty("function").GetProperty("arguments").GetString().Should().Be("{\"path\":");

        using var finish = ParseChunk(translator.Translate(
            """{"type":"message_delta","delta":{"stop_reason":"tool_use"},"usage":{"output_tokens":4}}"""));
        finish.RootElement.GetProperty("choices")[0].GetProperty("finish_reason").GetString().Should().Be("tool_calls");
    }

    [Fact]
    public void Translate_ThinkingDelta_MapsReasoningContent() {
        var translator = new AnthropicStreamEventTranslator();

        using var delta = ParseChunk(translator.Translate(
            """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"hmm"}}"""));

        delta.RootElement.GetProperty("choices")[0].GetProperty("delta").GetProperty("reasoning_content").GetString().Should().Be("hmm");
    }

    [Fact]
    public void Translate_PingAndUnknownEvents_ReturnNull() {
        var translator = new AnthropicStreamEventTranslator();

        translator.Translate("""{"type":"ping"}""").Should().BeNull();
        translator.Translate("""{"type":"future_event"}""").Should().BeNull();
        translator.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public void Translate_ErrorEvent_EmitsOpenAiErrorShape() {
        var translator = new AnthropicStreamEventTranslator();

        using var error = ParseChunk(translator.Translate(
            """{"type":"error","error":{"type":"overloaded_error","message":"busy"}}"""));

        error.RootElement.GetProperty("error").GetProperty("message").GetString().Should().Be("busy");
        error.RootElement.GetProperty("error").GetProperty("type").GetString().Should().Be("overloaded_error");
    }
}
