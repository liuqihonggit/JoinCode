namespace Core.Agents;


public sealed class AgentPromptBuilderTests {
    [Fact]
    public async Task BuildSystemPromptAsync_WithMcpServers_InjectsServerNames() {
        await using var builder = CreateBuilder();
        var promptContext = new AgentPromptContext {
            McpServers = ["filesystem", "git"],
        };

        var result = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "test task", null, promptContext);

        result.Should().Contain("filesystem");
        result.Should().Contain("git");
        result.Should().Contain("MCP");
    }

    [Fact]
    public async Task BuildSystemPromptAsync_WithAvailableSkills_InjectsSkillNames() {
        await using var builder = CreateBuilder();
        var promptContext = new AgentPromptContext {
            AvailableSkills = ["commit", "verify"],
        };

        var result = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "test task", null, promptContext);

        result.Should().Contain("commit");
        result.Should().Contain("verify");
        result.Should().Contain("技能");
    }

    [Fact]
    public async Task BuildSystemPromptAsync_WithSettingsSummary_InjectsSummary() {
        await using var builder = CreateBuilder();
        var promptContext = new AgentPromptContext {
            SettingsSummary = "权限模式: auto, 模型: test-model",
        };

        var result = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "test task", null, promptContext);

        result.Should().Contain("权限模式: auto");
        result.Should().Contain("配置");
    }

    [Fact]
    public async Task BuildSystemPromptAsync_WithNullPromptContext_BehavesAsBaseOverload() {
        await using var builder = CreateBuilder();

        var resultWithContext = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "test task", null, null);
        var resultWithoutContext = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "test task", null);

        resultWithContext.Should().Be(resultWithoutContext);
    }

    [Fact]
    public async Task BuildSystemPromptAsync_WithCriticalSystemReminder_NotInSystemPrompt() {
        // CriticalSystemReminder 改为每轮注入消息流(对齐 TS 原版),不在 system prompt 中
        var definition = new JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition {
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Code,
            WhenToUse = "code agent",
            SystemPrompt = "You are a code agent.",
            CriticalSystemReminder = "<critical>STAY FOCUSED</critical>",
        };
        await using var builder = CreateBuilder(definition);

        var result = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "test task", null);

        result.Should().NotContain("<critical>STAY FOCUSED</critical>");
    }

    [Fact]
    public async Task BuildSystemPromptAsync_WithoutCriticalSystemReminder_OmitsReminder() {
        var definition = new JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition {
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Code,
            WhenToUse = "code agent",
            SystemPrompt = "You are a code agent.",
        };
        await using var builder = CreateBuilder(definition);

        var result = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "test task", null);

        result.Should().NotContain("critical");
    }

    [Fact]
    public async Task BuildSystemPromptAsync_KnownBot_UsesYamlDefaultPrompt() {
        await using var builder = CreateBuilder();

        var result = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "修复登录接口", null);

        result.Should().Contain("代码执行子代理");
        result.Should().Contain("修复登录接口");
        result.Should().NotContain("你是一个专业的助手");
    }

    [Fact]
    public async Task BuildSystemPromptAsync_ModelDictionaryHit_UsesModelSpecificPrompt() {
        var catalog = BotPromptCatalog.Load(externalSources: [
            new PromptResourceSource("code.yml", """
                schema_version: 1
                bot: code
                description: 代码 bot
                default: |-
                  CODE_DEFAULT {{task}}
                models:
                  gpt-5: MODEL_SPECIFIC {{model}} {{task}}
                """)
        ]);
        await using var builder = CreateBuilder(botPromptCatalog: catalog);

        var matched = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "修复登录", null, model: "gpt-5");
        var fallback = await builder.BuildSystemPromptAsync(
            ExecutorVariant.Code.ToValue(), "修复登录", null, model: "claude-sonnet-4-5");

        matched.Should().Contain("MODEL_SPECIFIC gpt-5 修复登录");
        matched.Should().NotContain("CODE_DEFAULT");
        fallback.Should().Contain("CODE_DEFAULT 修复登录");
    }

    [Fact]
    public async Task BuildSystemPromptAsync_UnknownBot_UsesDefinitionSystemPrompt() {
        var definition = new JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition {
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Code,
            WhenToUse = "custom",
            SystemPrompt = "CUSTOM_DEFINITION_PROMPT",
        };
        await using var builder = CreateBuilder(definition);

        var result = await builder.BuildSystemPromptAsync("custom_unknown_bot", "任务", null);

        result.Should().Contain("CUSTOM_DEFINITION_PROMPT");
    }

    private static AgentPromptBuilder CreateBuilder(
        JoinCode.Abstractions.Prompts.ToolPrompts.AgentDefinition? definition = null,
        BotPromptCatalog? botPromptCatalog = null) {
        var definitionProviderMock = new Mock<IAgentDefinitionProvider>();
        definitionProviderMock
            .Setup(x => x.GetAgentDefinitionsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        definitionProviderMock
            .Setup(x => x.GetAgentDefinitionAsync(It.IsAny<AgentRole>(), It.IsAny<ExecutorVariant?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(definition);

        var contextAccessorMock = new Mock<ISubAgentContextAccessor>();

        return new AgentPromptBuilder(
            definitionProviderMock.Object,
            contextAccessorMock.Object,
            botPromptCatalog: botPromptCatalog);
    }
}