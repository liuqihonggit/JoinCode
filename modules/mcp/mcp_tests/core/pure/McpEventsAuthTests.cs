namespace Mcp.Tests;

/// <summary>
/// MCP 事件与认证挑战纯函数测试 — 对齐 Claude Code 2.1.349：
/// tools/call 结果 _meta.mcp/www_authenticate 或 isError "Authentication required" 识别与提示文案；
/// events/list 结果解析；全部开关层级（总开关 + 子开关）由环境变量门控。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class McpEventsAuthTests {
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void AuthChallenge_MetaStringOrArray_ReturnsChallengeText() {
        McpClient.McpAuthChallenge.TryRead(Json("""{"isError":true,"_meta":{"mcp/www_authenticate":"Bearer realm=\"osf\""}}"""))
            .Should().Be("Bearer realm=\"osf\"");
        McpClient.McpAuthChallenge.TryRead(Json("""{"_meta":{"mcp/www_authenticate":["Bearer a","scope=\"read\""]}}"""))
            .Should().Be("Bearer a; scope=\"read\"");
    }

    [Fact]
    public void AuthChallenge_IsErrorTextOrNormalResult_Distinguishes() {
        McpClient.McpAuthChallenge.TryRead(Json("""{"isError":true,"content":[{"type":"text","text":"Authentication required: no token"}]}"""))
            .Should().Be("Authentication required");
        McpClient.McpAuthChallenge.TryRead(Json("""{"content":[{"type":"text","text":"Authentication required"}]}"""))
            .Should().BeNull();
        McpClient.McpAuthChallenge.TryRead(Json("""{"content":[{"type":"text","text":"ok"}]}""")).Should().BeNull();
        McpClient.McpAuthChallenge.TryRead(null).Should().BeNull();
    }

    [Fact]
    public void AuthChallenge_Describe_NamesServerAndAction() {
        var message = McpClient.McpAuthChallenge.Describe("osfoundry", "Bearer realm=\"api\"");

        message.Should().Contain("osfoundry");
        message.Should().Contain("Bearer realm=\"api\"");
        message.Should().Contain("/mcp status");
        McpClient.McpAuthChallenge.Describe(null, "").Should().Contain("MCP 服务器");
    }

    [Fact]
    public void Events_ParseList_ReadsNamedEventsAndSkipsInvalid() {
        var events = McpClient.McpEvents.ParseList(Json("""{"events":[{"name":"ads.report","description":"报表生成"},{"description":"无名字"},{"name":"ping"}]}"""));

        events.Should().HaveCount(2);
        events[0].Name.Should().Be("ads.report");
        events[0].Description.Should().Be("报表生成");
        events[1].Name.Should().Be("ping");
        events[1].Description.Should().BeEmpty();
        McpClient.McpEvents.ParseList(Json("""{"events":[]}""")).Should().BeEmpty();
        McpClient.McpEvents.ParseList(Json("""{"result":1}""")).Should().BeEmpty();
        McpClient.McpEvents.ParseList(null).Should().BeEmpty();
    }

    [Fact]
    public void Flags_AuthPromptAndEvents_GateByEnvironment() {
        var prevAuth = Environment.GetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT");
        var prevHint = Environment.GetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT_HINT");
        var prevEvents = Environment.GetEnvironmentVariable("JCC_MCP_EVENTS");
        var prevSubscribe = Environment.GetEnvironmentVariable("JCC_MCP_EVENTS_SUBSCRIBE");
        try {
            Environment.SetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT", "0");
            Environment.SetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT_HINT", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_EVENTS", "0");
            Environment.SetEnvironmentVariable("JCC_MCP_EVENTS_SUBSCRIBE", "1");
            JccFeatureFlags.McpSignInPromptEnabled.Should().BeFalse();
            JccFeatureFlags.McpSignInPromptHintEnabled.Should().BeFalse();
            JccFeatureFlags.McpEventsEnabled.Should().BeFalse();
            JccFeatureFlags.McpEventsSubscribeEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_EVENTS", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT_HINT", "0");
            Environment.SetEnvironmentVariable("JCC_MCP_EVENTS_SUBSCRIBE", "0");
            JccFeatureFlags.McpSignInPromptEnabled.Should().BeTrue();
            JccFeatureFlags.McpEventsEnabled.Should().BeTrue();
            JccFeatureFlags.McpSignInPromptHintEnabled.Should().BeFalse();
            JccFeatureFlags.McpEventsSubscribeEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT_HINT", "1");
            Environment.SetEnvironmentVariable("JCC_MCP_EVENTS_SUBSCRIBE", "1");
            JccFeatureFlags.McpSignInPromptHintEnabled.Should().BeTrue();
            JccFeatureFlags.McpEventsSubscribeEnabled.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT", prevAuth);
            Environment.SetEnvironmentVariable("JCC_MCP_SIGN_IN_PROMPT_HINT", prevHint);
            Environment.SetEnvironmentVariable("JCC_MCP_EVENTS", prevEvents);
            Environment.SetEnvironmentVariable("JCC_MCP_EVENTS_SUBSCRIBE", prevSubscribe);
        }
    }
}
