namespace Hub.Tests;

public class AnthropicProtocolTranslatorTests {
    private static JsonDocument TranslateRequest(string openAiJson)
        => JsonDocument.Parse(AnthropicProtocolTranslator.TranslateRequest(openAiJson));

    [Fact]
    public void TranslateRequest_SystemMessages_AreCollectedIntoSystemString() {
        using var doc = TranslateRequest("""
            {"model":"claude-x","messages":[
              {"role":"system","content":"sys A"},
              {"role":"system","content":"sys B"},
              {"role":"user","content":"hi"}]}
            """);

        var root = doc.RootElement;
        root.GetProperty("system").GetString().Should().Be("sys A\n\nsys B");
        var messages = root.GetProperty("messages");
        messages.GetArrayLength().Should().Be(1);
        messages[0].GetProperty("role").GetString().Should().Be("user");
        messages[0].GetProperty("content")[0].GetProperty("text").GetString().Should().Be("hi");
    }

    [Fact]
    public void TranslateRequest_ToolCallsAndToolResults_MapToToolUseAndToolResult() {
        using var doc = TranslateRequest("""
            {"model":"claude-x","messages":[
              {"role":"user","content":"read file"},
              {"role":"assistant","content":null,"tool_calls":[
                {"id":"call_1","type":"function","function":{"name":"Read","arguments":"{\"path\":\"a.txt\"}"}}]},
              {"role":"tool","tool_call_id":"call_1","content":"file body"},
              {"role":"assistant","content":"done"}]}
            """);

        var messages = doc.RootElement.GetProperty("messages");
        messages.GetArrayLength().Should().Be(4);

        var toolUse = messages[1].GetProperty("content")[0];
        toolUse.GetProperty("type").GetString().Should().Be("tool_use");
        toolUse.GetProperty("id").GetString().Should().Be("call_1");
        toolUse.GetProperty("name").GetString().Should().Be("Read");
        toolUse.GetProperty("input").GetProperty("path").GetString().Should().Be("a.txt");

        var toolResult = messages[2].GetProperty("content")[0];
        messages[2].GetProperty("role").GetString().Should().Be("user");
        toolResult.GetProperty("type").GetString().Should().Be("tool_result");
        toolResult.GetProperty("tool_use_id").GetString().Should().Be("call_1");
        toolResult.GetProperty("content").GetString().Should().Be("file body");

        messages[3].GetProperty("role").GetString().Should().Be("assistant");
        messages[3].GetProperty("content")[0].GetProperty("text").GetString().Should().Be("done");
    }

    [Fact]
    public void TranslateRequest_ToolsAndToolChoice_MapToAnthropicSchema() {
        using var doc = TranslateRequest("""
            {"model":"claude-x","tool_choice":"auto",
             "tools":[{"type":"function","function":{"name":"t1","description":"d1",
               "parameters":{"type":"object","properties":{"q":{"type":"string"}}}}}],
             "messages":[{"role":"user","content":"hi"}]}
            """);

        var root = doc.RootElement;
        var tool = root.GetProperty("tools")[0];
        tool.GetProperty("name").GetString().Should().Be("t1");
        tool.GetProperty("description").GetString().Should().Be("d1");
        tool.GetProperty("input_schema").GetProperty("type").GetString().Should().Be("object");
        tool.TryGetProperty("type", out _).Should().BeFalse();
        root.GetProperty("tool_choice").GetProperty("type").GetString().Should().Be("auto");
    }

    [Fact]
    public void TranslateRequest_ToolDescriptions_OverrideSameNameTool() {
        using var doc = TranslateRequest("""
            {"model":"claude-x","tool_choice":"auto",
             "tools":[{"type":"function","function":{"name":"t1","description":"placeholder"}}],
             "tool_descriptions":[
               {"type":"function","function":{"name":"t1","description":"detailed"}},
               {"type":"function","function":{"name":"t2","description":"extra"}}],
             "messages":[{"role":"user","content":"hi"}]}
            """);

        var tools = doc.RootElement.GetProperty("tools");
        tools.GetArrayLength().Should().Be(2);
        tools[0].GetProperty("name").GetString().Should().Be("t1");
        tools[0].GetProperty("description").GetString().Should().Be("detailed");
        tools[1].GetProperty("name").GetString().Should().Be("t2");
    }

    [Fact]
    public void TranslateRequest_ReasoningEffort_EnablesThinkingAndRaisesMaxTokens() {
        using var doc = TranslateRequest("""
            {"model":"claude-x","reasoning_effort":"high","max_tokens":4096,
             "messages":[{"role":"user","content":"hi"}]}
            """);

        var root = doc.RootElement;
        root.GetProperty("thinking").GetProperty("type").GetString().Should().Be("enabled");
        root.GetProperty("thinking").GetProperty("budget_tokens").GetInt32().Should().Be(32000);
        root.GetProperty("max_tokens").GetInt32().Should().Be(33024);
    }

    [Fact]
    public void TranslateRequest_MissingMaxTokens_DefaultsTo4096() {
        using var doc = TranslateRequest("""
            {"model":"claude-x","messages":[{"role":"user","content":"hi"}]}
            """);

        doc.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(4096);
        doc.RootElement.TryGetProperty("thinking", out _).Should().BeFalse();
    }

    [Fact]
    public void TranslateRequest_DataUrlImage_BecomesBase64Source() {
        using var doc = TranslateRequest("""
            {"model":"claude-x","messages":[
              {"role":"user","content":[
                {"type":"text","text":"look"},
                {"type":"image_url","image_url":{"url":"data:image/png;base64,AAAA"}}]}]}
            """);

        var image = doc.RootElement.GetProperty("messages")[0].GetProperty("content")[1];
        image.GetProperty("type").GetString().Should().Be("image");
        image.GetProperty("source").GetProperty("type").GetString().Should().Be("base64");
        image.GetProperty("source").GetProperty("media_type").GetString().Should().Be("image/png");
        image.GetProperty("source").GetProperty("data").GetString().Should().Be("AAAA");
    }

    [Fact]
    public void TranslateResponse_MapsTextThinkingToolUseAndUsage() {
        var openAiJson = AnthropicProtocolTranslator.TranslateResponse("""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-x",
             "content":[
               {"type":"thinking","thinking":"hmm"},
               {"type":"text","text":"hello"},
               {"type":"tool_use","id":"toolu_1","name":"Read","input":{"path":"a.txt"}}],
             "stop_reason":"tool_use",
             "usage":{"input_tokens":10,"cache_read_input_tokens":5,"cache_creation_input_tokens":2,"output_tokens":7}}
            """);

        using var doc = JsonDocument.Parse(openAiJson);
        var root = doc.RootElement;
        root.GetProperty("object").GetString().Should().Be("chat.completion");
        root.GetProperty("id").GetString().Should().Be("msg_1");

        var choice = root.GetProperty("choices")[0];
        choice.GetProperty("finish_reason").GetString().Should().Be("tool_calls");
        var message = choice.GetProperty("message");
        message.GetProperty("content").GetString().Should().Be("hello");
        message.GetProperty("reasoning_content").GetString().Should().Be("hmm");
        var toolCall = message.GetProperty("tool_calls")[0];
        toolCall.GetProperty("id").GetString().Should().Be("toolu_1");
        toolCall.GetProperty("function").GetProperty("name").GetString().Should().Be("Read");
        toolCall.GetProperty("function").GetProperty("arguments").GetString().Should().Contain("\"a.txt\"");

        var usage = root.GetProperty("usage");
        usage.GetProperty("prompt_tokens").GetInt32().Should().Be(17);
        usage.GetProperty("completion_tokens").GetInt32().Should().Be(7);
        usage.GetProperty("total_tokens").GetInt32().Should().Be(24);
        usage.GetProperty("prompt_tokens_details").GetProperty("cached_tokens").GetInt32().Should().Be(5);
    }

    [Theory]
    [InlineData("""{"id":"m","model":"c","content":[{"type":"text","text":"x"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}""", "stop")]
    [InlineData("""{"id":"m","model":"c","content":[{"type":"text","text":"x"}],"stop_reason":"max_tokens","usage":{"input_tokens":1,"output_tokens":1}}""", "length")]
    [InlineData("""{"id":"m","model":"c","content":[{"type":"text","text":"x"}],"stop_reason":"stop_sequence","usage":{"input_tokens":1,"output_tokens":1}}""", "stop")]
    public void TranslateResponse_MapsStopReasons(string anthropicResponseJson, string expectedFinishReason) {
        var openAiJson = AnthropicProtocolTranslator.TranslateResponse(anthropicResponseJson);

        using var doc = JsonDocument.Parse(openAiJson);
        doc.RootElement.GetProperty("choices")[0].GetProperty("finish_reason").GetString().Should().Be(expectedFinishReason);
    }

    [Fact]
    public void TranslateError_ExtractsAnthropicMessage() {
        using var doc = JsonDocument.Parse(AnthropicProtocolTranslator.TranslateError(
            """{"type":"error","error":{"type":"invalid_request_error","message":"bad input"}}"""));

        doc.RootElement.GetProperty("error").GetProperty("message").GetString().Should().Be("bad input");
        doc.RootElement.GetProperty("error").GetProperty("type").GetString().Should().Be("invalid_request_error");
    }
}
