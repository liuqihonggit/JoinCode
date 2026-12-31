namespace Core.Tests.Skills;

[Collection("EnvFlags")]
public sealed class RememberSkillTests {
    [Fact]
    public void CreateDefinition_TopicMode_UsesMemoryTopicWriteWithStructuredArguments() {
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "1");
        try {
            var skill = Core.Skills.BuiltIn.RememberSkill.CreateDefinition();

            skill.Steps.Should().ContainSingle();
            var step = skill.Steps[0];
            step.Type.Should().Be(SkillStepType.Tool);
            step.Tool.Should().Be(MemoryToolNameEnumConstants.MemoryTopicWrite);
            step.ToolArguments.Should().ContainKeys("slug", "title", "summary", "content");
            step.ToolArguments["slug"].Should().Be("{{slug}}");
            step.ToolArguments["content"].Should().Be("{{content}}");
            skill.Steps.SelectMany(s => new[] { s.Tool }).Should().NotContain("memory_save");
            skill.Description.Should().Contain("40,000");
            skill.Parameters.Keys.Should().Contain(["slug", "title", "summary", "content"]);
            step.Prompt.Should().Contain("不记用户语气");
            skill.Parameters["content"].Description.Should().Contain("不记用户语气");
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
        }
    }

    [Fact]
    public void CreateDefinition_TopicLayersOff_FallsBackToFlatMetaWrite() {
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "0");
        try {
            var skill = Core.Skills.BuiltIn.RememberSkill.CreateDefinition();

            skill.Steps.Should().ContainSingle();
            skill.Steps[0].Tool.Should().Be(MemoryToolNameEnumConstants.MemoryMetaWrite);
            skill.Steps[0].ToolArguments.Should().ContainKey("content");
            skill.Parameters.Keys.Should().Contain("content");
            skill.Parameters.Keys.Should().NotContain("slug");
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
        }
    }

    [Fact]
    public async Task ExecutionMiddleware_StructuredToolArguments_ResolvesTopicParameters() {
        var prevTopic = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS");
        Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "1");
        try {
            var gateway = new Mock<IToolExecutionGateway>();
            Mock<IQueryEngine> queryEngine = new();
            Dictionary<string, JsonElement>? captured = null;
            gateway
                .Setup(x => x.ExecuteAsync(
                    It.IsAny<ToolName>(),
                    It.IsAny<Dictionary<string, JsonElement>>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<ToolProgressCallback?>()))
                .Callback<ToolName, Dictionary<string, JsonElement>, CancellationToken, ToolProgressCallback?>((_, args, _, _) => captured = args)
                .ReturnsAsync(new ToolResult {
                    IsError = false,
                    Content = new List<ToolContent> { new() { Type = ToolContentType.Text, Text = "ok" } }
                });

            await using var middleware = new SkillExecutionMiddleware(queryEngine.Object, gateway.Object, new VariableResolver());
            var skill = Core.Skills.BuiltIn.RememberSkill.CreateDefinition();
            var context = new SkillContext {
                SkillName = "remember",
                Skill = skill,
                ExecutionContext = new ExecutionContext(CancellationToken.None),
                CancellationToken = CancellationToken.None,
                Parameters = new Dictionary<string, JsonElement> {
                    ["slug"] = JsonDocument.Parse("\"rule_a\"").RootElement.Clone(),
                    ["title"] = JsonDocument.Parse("\"规则A\"").RootElement.Clone(),
                    ["summary"] = JsonDocument.Parse("\"索引摘要A\"").RootElement.Clone(),
                    ["content"] = JsonDocument.Parse("\"元记忆规则A\"").RootElement.Clone()
                }
            };

            await middleware.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None).ConfigureAwait(true);

            captured.Should().NotBeNull();
            captured!.Should().ContainKey("slug");
            captured["slug"].GetString().Should().Be("rule_a");
            captured["title"].GetString().Should().Be("规则A");
            captured["summary"].GetString().Should().Be("索引摘要A");
            captured["content"].GetString().Should().Be("元记忆规则A");
            captured.Should().NotContainKey("input");
            context.Result.Should().NotBeNull();
            context.Result!.Success.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", prevTopic);
        }
    }
}