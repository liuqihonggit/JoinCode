// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Llm.Tests.Adapters.LLM.QueryServices.OpenAI;


public class OpenAIQueryServiceTests {
    private static OpenAIQueryService CreateService(string provider = "openai") {
        var kind = ProtocolKind.OpenAiCompatible;
        var config = new ProviderConfig {
            Vendor = provider,
            ApiKey = "sk-test",
            ModelId = "test-model",
            Definition = new FallbackProviderDefinition(kind)
        };
        return new OpenAIQueryService(config);
    }

    #region CreateRequest

    [Fact]
    public void CreateRequest_DefaultSettings_UsesConfigModelId() {
        var service = CreateService();
        var history = new MessageList { new(MessageRole.User, "hi") };

        var request = service.CreateRequest(history, null, stream: false, null);

        request.Model.Should().Be("test-model");
        request.Stream.Should().BeFalse();
        request.Messages.Should().ContainSingle();
    }

    [Fact]
    public void CreateRequest_AfterRuntimeModelSwitch_UsesNewModel() {
        // 「运行时换模型对后续回合生效」的请求侧一半：写回侧见
        // FastModeServiceTests.SetPrimaryModel_Should_Write_Through_To_ProviderConfig。
        // 若请求模型是构造期快照，写回再及时也只对下一次进程启动有效。
        var config = new ProviderConfig {
            Vendor = "openai",
            ApiKey = "sk-test",
            ModelId = "old-model",
            Definition = new FallbackProviderDefinition(ProtocolKind.OpenAiCompatible),
        };
        var service = new OpenAIQueryService(config);
        var history = new MessageList { new(MessageRole.User, "hi") };

        var beforeSwitch = service.CreateRequest(history, null, stream: false, null);

        // 等价于 /model 与 SDK set_model 落地的那一步写回
        config.ModelId = "new-model";
        var afterSwitch = service.CreateRequest(history, null, stream: false, null);

        beforeSwitch.Model.Should().Be("old-model");
        afterSwitch.Model.Should().Be("new-model", "请求模型必须每轮重新读取配置，否则切模型只对重启后的进程生效");
    }

    [Fact]
    public void CreateRequest_FastMode_UsesFastModelId() {
        var service = CreateService();
        var history = new MessageList();
        var options = new ChatOptions {
            FastMode = true,
            FastModelId = "test-model"
        };

        var request = service.CreateRequest(history, options, stream: false, null);

        request.Model.Should().Be("test-model");
    }

    [Fact]
    public void CreateRequest_FastModeWithoutFastModelId_KeepsConfigModel() {
        var service = CreateService();
        var options = new ChatOptions { FastMode = true };

        var request = service.CreateRequest(new MessageList(), options, stream: false, null);

        request.Model.Should().Be("test-model");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void CreateRequest_StreamEnabled_IncludesUsageOption() {
        var service = CreateService();

        var request = service.CreateRequest(new MessageList(), null, stream: true, null);

        request.StreamOptions.Should().NotBeNull();
        request.StreamOptions!.IncludeUsage.Should().BeTrue();
    }

    [Fact]
    public void CreateRequest_EffortLevel_SetsReasoningEffort() {
        var service = CreateService();
        var options = new ChatOptions { EffortLevel = EffortLevel.Medium };

        var request = service.CreateRequest(new MessageList(), options, stream: false, null);

        request.ReasoningEffort.Should().Be("medium");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void CreateRequest_ThinkingEnabled_SetsThinkingField() {
        var service = CreateService();
        var options = new ChatOptions { ThinkingEnabled = true };

        var request = service.CreateRequest(new MessageList(), options, stream: false, null);

        request.Thinking.Should().NotBeNull();
        request.Thinking!.Type.Should().Be("enabled",
            "DeepSeek V4 通过 thinking type enabled 开启思考模式");
    }

    [Fact]
    public void CreateRequest_ThinkingDisabled_DoesNotSetThinking() {
        var service = CreateService();
        var options = new ChatOptions { ThinkingEnabled = false };

        var request = service.CreateRequest(new MessageList(), options, stream: false, null);

        request.Thinking.Should().BeNull("ThinkingEnabled=false 时不发 thinking 字段");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task CreateRequest_ToolChoiceAutoWithKernel_BuildsTools() {
        var service = CreateService();
        await using var kernel = new ChatClient(new Mock<IQueryService>().Object);
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.CoreTools, [
            new ToolDef("read", "Read a file")
        ]));
        var options = new ChatOptions { ToolChoice = ToolChoice.AutoInvoke };

        var request = service.CreateRequest(new MessageList(), options, stream: false, kernel);

        request.Tools.Should().NotBeNull();
        request.Tools.Should().ContainSingle();
        request.ToolChoice.Should().Be("auto");
        request.Tools![0].Function.Name.Should().Be("read");
    }

    [Fact]
    public void CreateRequest_ToolChoiceAutoWithoutKernel_DoesNotAddTools() {
        var service = CreateService();
        var options = new ChatOptions { ToolChoice = ToolChoice.AutoInvoke };

        var request = service.CreateRequest(new MessageList(), options, stream: false, null);

        request.Tools.Should().BeEmpty();
    }

    [Fact]
    public void CreateRequest_TransfersTemperatureMaxTokensTopP() {
        var service = CreateService();
        var options = new ChatOptions {
            Temperature = 0.5f,
            MaxTokens = 100,
            TopP = 0.9f,
            FrequencyPenalty = 0.1f,
            PresencePenalty = 0.2f
        };

        var request = service.CreateRequest(new MessageList(), options, stream: false, null);

        request.Temperature.Should().Be(0.5f);
        request.MaxTokens.Should().Be(100);
        request.TopP.Should().Be(0.9f);
        request.FrequencyPenalty.Should().Be(0.1f);
        request.PresencePenalty.Should().Be(0.2f);
    }

    #endregion

    #region ConvertToOpenAIMessage

    [Fact]
    public void ConvertToOpenAIMessage_UserMessage_MapsRoleAndContent() {
        var message = new ApiMessage(MessageRole.User, "hello");

        var result = OpenAIQueryService.ConvertToOpenAIMessage(message);

        result.Role.Should().Be("user");
        result.Content?.Text.Should().Be("hello");
    }

    [Fact]
    public void ConvertToOpenAIMessage_AssistantMessage_MapsRoleAndContent() {
        var message = new ApiMessage(MessageRole.Assistant, "hi there");

        var result = OpenAIQueryService.ConvertToOpenAIMessage(message);

        result.Role.Should().Be("assistant");
        result.Content?.Text.Should().Be("hi there");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ConvertToOpenAIMessage_AssistantWithToolCalls_MapsToolCallsAndClearsContent() {
        var entries = new[]
        {
            new ToolCallEntry { Id = "1", Name = "ToolA", Arguments = "{}" }
        };
        var metadata = ToolCallEntry.BuildAssistantMetadata(entries);
        var message = new ApiMessage(MessageRole.Assistant, "ignored", metadata);

        var result = OpenAIQueryService.ConvertToOpenAIMessage(message);

        result.ToolCalls.Should().NotBeNull();
        result.ToolCalls.Should().ContainSingle();
        result.ToolCalls![0].Id.Should().Be("1");
        result.ToolCalls[0].Function!.Name.Should().Be("ToolA");
        result.Content.Should().BeNull();
    }

    [Fact]
    public void ConvertToOpenAIMessage_ToolMessage_MapsToolCallId() {
        var metadata = ToolCallEntry.BuildToolResultMetadata("call-1", "ToolA");
        var message = new ApiMessage(MessageRole.Tool, "result", metadata);

        var result = OpenAIQueryService.ConvertToOpenAIMessage(message);

        result.Role.Should().Be("tool");
        result.ToolCallId.Should().Be("call-1");
        result.Name.Should().Be("ToolA");
        result.Content?.Text.Should().Be("result");
    }

    #endregion

    #region ConvertToApiMessage

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ConvertToApiMessage_WithUsage_IncludesUsageMetadata() {
        var choice = new OpenAIChoice {
            Message = new OpenAIApiMessage { Role = "assistant", Content = "ok" },
            FinishReason = "stop"
        };
        var usage = new OpenAIUsage {
            PromptTokens = 10,
            CompletionTokens = 5,
            TotalTokens = 15
        };

        var result = OpenAIQueryService.ConvertToApiMessage(choice, usage);

        result.Metadata.Should().NotBeNull();
        result.Metadata!.Should().ContainKey("Usage");
        result.Metadata.Should().ContainKey("FinishReason");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ConvertToApiMessage_WithReasoningContent_IncludesMetadata() {
        var choice = new OpenAIChoice {
            Message = new OpenAIApiMessage {
                Role = "assistant",
                Content = "ok",
                ReasoningContent = "thinking"
            },
            FinishReason = "stop"
        };

        var result = OpenAIQueryService.ConvertToApiMessage(choice, null);

        result.Metadata.Should().ContainKey("reasoning_content");
        result.Metadata!["reasoning_content"].GetString().Should().Be("thinking");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ConvertToApiMessage_WithToolCalls_IncludesToolCallMetadata() {
        var choice = new OpenAIChoice {
            Message = new OpenAIApiMessage {
                Role = "assistant",
                Content = "calling",
                ToolCalls =
                [
                    new OpenAIToolCall
                    {
                        Id = "call-1",
                        Function = new OpenAIToolCallFunction { Name = "ToolA", Arguments = "{\"x\":1}" }
                    }
                ]
            },
            FinishReason = "tool_calls"
        };

        var result = OpenAIQueryService.ConvertToApiMessage(choice, null);

        result.Metadata.Should().ContainKeys("AllToolCalls", "ToolCalls");
        result.Metadata!["AllToolCalls"].ValueKind.Should().Be(JsonValueKind.Array);
        result.Metadata!["AllToolCalls"].GetArrayLength().Should().Be(1);
    }

    [Fact]
    public void ConvertToApiMessage_InvalidRole_FallsBackToAssistant() {
        var choice = new OpenAIChoice {
            Message = new OpenAIApiMessage { Role = "unknown", Content = "ok" },
            FinishReason = "stop"
        };

        var result = OpenAIQueryService.ConvertToApiMessage(choice, null);

        result.Role.Should().Be(MessageRole.Assistant);
    }

    #endregion

    #region 首轮 tools 只读 base.yaml — BuildBaseTools（ADR 0157 步骤 8）

    [Fact]
    public async Task BuildBaseTools_OnlyBaseTools_ToolsPopulated() {
        await using var kernel = new ChatClient(new Mock<IQueryService>().Object);
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.CoreTools, [
            new ToolDef("read", "Read a file"),
            new ToolDef("write", "Write a file")
        ]));

        var tools = OpenAIQueryService.BuildBaseTools(kernel);

        tools.Should().HaveCount(2);
        tools.Select(t => t.Function.Name).Should().Contain(["read", "write"]);
    }

    [Fact]
    public async Task BuildBaseTools_NonBaseTools_ExcludedFromProtocolField() {
        await using var kernel = new ChatClient(new Mock<IQueryService>().Object);
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.McpTools, [
            new ToolDef("mcp.server1.tool1", "MCP tool 1"),
            new ToolDef("mcp.server2.tool2", "MCP tool 2")
        ]));

        var tools = OpenAIQueryService.BuildBaseTools(kernel);

        // 非基础工具一律不进 tools 字段 —— 它们改成独立 CLI.exe，靠 bash 探索发现
        tools.Should().BeEmpty();
    }

    [Fact]
    public async Task BuildBaseTools_MixedTools_OnlyBaseToolsSurvive() {
        await using var kernel = new ChatClient(new Mock<IQueryService>().Object);
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.CoreTools, [
            new ToolDef("read", "Read a file"),
            new ToolDef("grep", "Not a base tool")
        ]));
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.McpTools, [
            new ToolDef("mcp.tool1", "MCP tool 1")
        ]));

        var tools = OpenAIQueryService.BuildBaseTools(kernel);

        tools.Should().ContainSingle();
        tools[0].Function.Name.Should().Be("read");
        // 描述以 base.yaml 为准，不是内核特性里的那句
        tools[0].Function.Description.Should().Be("读取指定路径的文件内容，可按行偏移与行数限制截取");
    }

    #endregion

    #region Two-Phase Tool Loading — CreateSecondRequestWithDescriptions

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task CreateSecondRequestWithDescriptions_ValidToolNames_BuildsDescriptions() {
        await using var kernel = new ChatClient(new Mock<IQueryService>().Object);
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.McpTools, [
            new ToolDef("mcp.tool1", "MCP tool 1"),
            new ToolDef("mcp.tool2", "MCP tool 2")
        ]));

        var originalRequest = new OpenAIChatRequest {
            Model = "test-model",
            Messages = [new OpenAIApiMessage { Role = "user", Content = "hi" }],
            Stream = true
        };
        var descRequestContent = """{"tools":["mcp.tool1","mcp.tool2"]}""";

        var secondRequest = OpenAIQueryService.CreateSecondRequestWithDescriptions(originalRequest, descRequestContent, kernel);

        secondRequest.ToolDescriptions.Should().HaveCount(2);
        secondRequest.ToolDescriptions!.Select(t => t.Function.Name).Should().Contain(["mcp.tool1", "mcp.tool2"]);
        secondRequest.Model.Should().Be("test-model");
        secondRequest.Stream.Should().BeTrue();
    }

    [Fact]
    public async Task CreateSecondRequestWithDescriptions_UnknownToolNames_DescriptionsEmpty() {
        await using var kernel = new ChatClient(new Mock<IQueryService>().Object);
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.McpTools, [
            new ToolDef("mcp.tool1", "MCP tool 1")
        ]));

        var originalRequest = new OpenAIChatRequest { Model = "test-model" };
        var descRequestContent = """{"tools":["nonexistent.tool"]}""";

        var secondRequest = OpenAIQueryService.CreateSecondRequestWithDescriptions(originalRequest, descRequestContent, kernel);

        secondRequest.ToolDescriptions.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSecondRequestWithDescriptions_PreservesOriginalFields() {
        await using var kernel = new ChatClient(new Mock<IQueryService>().Object);
        kernel.Plugins.Add(new ToolGroup(ToolGroupNameConstants.McpTools, [
            new ToolDef("mcp.tool1", "MCP tool 1")
        ]));

        var originalRequest = new OpenAIChatRequest {
            Model = "test-model",
            Messages = [new OpenAIApiMessage { Role = "user", Content = "test" }],
            Stream = true,
            Temperature = 0.7f,
            MaxTokens = 1000,
            Tools = [new OpenAITool { Function = new OpenAIFunctionDefinition { Name = "read" } }],
            ToolGroups = [new OpenAIToolGroup { Name = "mcp_tools", Tools = ["mcp.tool1"] }]
        };
        var descRequestContent = """{"tools":["mcp.tool1"]}""";

        var secondRequest = OpenAIQueryService.CreateSecondRequestWithDescriptions(originalRequest, descRequestContent, kernel);

        secondRequest.Model.Should().Be("test-model");
        secondRequest.Temperature.Should().Be(0.7f);
        secondRequest.MaxTokens.Should().Be(1000);
        secondRequest.Tools.Should().BeSameAs(originalRequest.Tools);
        secondRequest.ToolGroups.Should().BeSameAs(originalRequest.ToolGroups);
        secondRequest.ToolDescriptions.Should().ContainSingle();
    }

    #endregion

    #region ConvertToOpenAIMessage — 多模态 ContentBlocks → image_url

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ConvertToOpenAIMessage_ImageContentBlock_ConvertsToImageUrlPart() {
        var msg = new ApiMessage(MessageRole.User, "What is in this image?") {
            ContentBlocks = [new ToolContent { Type = ToolContentType.Image, Data = "iVBORw0KGgo=", MimeType = "image/png" }]
        };

        var result = OpenAIQueryService.ConvertToOpenAIMessage(msg);

        result.Content!.Parts.Should().NotBeNull();
        result.Content.Parts!.Should().HaveCount(2);
        result.Content.Parts[0].Type.Should().Be("text");
        result.Content.Parts[0].Text.Should().Be("What is in this image?");
        result.Content.Parts[1].Type.Should().Be("image_url");
        result.Content.Parts[1].ImageUrl!.Url.Should().Be("data:image/png;base64,iVBORw0KGgo=");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ConvertToOpenAIMessage_TextOnly_NoContentBlocks_SerializesAsString() {
        var msg = new ApiMessage(MessageRole.User, "plain text");

        var result = OpenAIQueryService.ConvertToOpenAIMessage(msg);

        result.Content!.Text.Should().Be("plain text");
        result.Content.Parts.Should().BeEmpty();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void ConvertToOpenAIMessage_TextContentBlock_AddsTextPart() {
        var msg = new ApiMessage(MessageRole.User, "prefix") {
            ContentBlocks = [new ToolContent { Type = ToolContentType.Text, Text = "block text" }]
        };

        var result = OpenAIQueryService.ConvertToOpenAIMessage(msg);

        result.Content!.Parts.Should().NotBeNull();
        result.Content.Parts!.Should().HaveCount(2);
        result.Content.Parts[0].Text.Should().Be("prefix");
        result.Content.Parts[1].Text.Should().Be("block text");
    }

    #endregion

    #region BuildParameters — schema 构建

    [Fact]
    public void BuildParameters_EmptyParameters_ReturnsDefaultInstance() {
        var result = OpenAIQueryService.BuildParameters([]);

        result.Should().NotBeNull();
        result.Properties.Should().BeEmpty();
        result.Required.Should().BeEmpty();
    }

    [Fact]
    public void BuildParameters_SingleParam_MapsNameAndType() {
        var param = new ToolParam("query", "", typeof(string), false);

        var result = OpenAIQueryService.BuildParameters([param]);

        result.Properties.Should().ContainKey("query");
        result.Properties["query"].Type.Should().Be("string");
        result.Required.Should().BeEmpty();
    }

    [Theory]
    [InlineData(typeof(int), "integer")]
    [InlineData(typeof(long), "integer")]
    [InlineData(typeof(float), "number")]
    [InlineData(typeof(double), "number")]
    [InlineData(typeof(decimal), "number")]
    [InlineData(typeof(bool), "boolean")]
    [InlineData(typeof(string), "string")]
    public void BuildParameters_VariousClrTypes_MappedToJsonSchemaType(Type clrType, string expected) {
        var param = new ToolParam("p", "", clrType, false);

        var result = OpenAIQueryService.BuildParameters([param]);

        result.Properties["p"].Type.Should().Be(expected);
    }

    [Fact]
    public void BuildParameters_NullParameterType_DefaultsToString() {
        var param = new ToolParam("p", "", null, false);

        var result = OpenAIQueryService.BuildParameters([param]);

        result.Properties["p"].Type.Should().Be("string");
    }

    [Fact]
    public void BuildParameters_WithDescription_SetsDescription() {
        var param = new ToolParam("q", "the query", typeof(string), false);

        var result = OpenAIQueryService.BuildParameters([param]);

        result.Properties["q"].Description.Should().Be("the query");
    }

    [Fact]
    public void BuildParameters_EmptyDescription_DescriptionIsNull() {
        var param = new ToolParam("q", "", typeof(string), false);

        var result = OpenAIQueryService.BuildParameters([param]);

        result.Properties["q"].Description.Should().BeNull();
    }

    [Fact]
    public void BuildParameters_RequiredParam_AddedToRequiredList() {
        var param = new ToolParam("q", "", typeof(string), true);

        var result = OpenAIQueryService.BuildParameters([param]);

        result.Required.Should().ContainSingle().Which.Should().Be("q");
    }

    [Fact]
    public void BuildParameters_MultipleParams_AllMappedWithRequired() {
        var parameters = new ToolParam[] {
            new("a", "param a", typeof(int), true),
            new("b", "", typeof(string), false),
            new("c", "", typeof(bool), true)
        };

        var result = OpenAIQueryService.BuildParameters(parameters);

        result.Properties.Should().HaveCount(3);
        result.Required.Should().ContainInOrder(["a", "c"]);
        result.Required.Should().NotContain("b");
    }

    #endregion
}