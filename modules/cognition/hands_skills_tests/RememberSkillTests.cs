namespace Core.Tests.Skills;

[Collection("EnvFlags")]
public sealed class RememberSkillTests {
    [Fact]
    public void CreateDefinition_FixedMode_UsesMemoryMetaWriteWithStructuredArguments() {
        var skill = Core.Skills.BuiltIn.RememberSkill.CreateDefinition();

        skill.Steps.Should().ContainSingle();
        var step = skill.Steps[0];
        step.Type.Should().Be(SkillStepType.Tool);
        step.Tool.Should().Be(MemoryToolNameEnumConstants.MemoryMetaWrite);
        step.ToolArguments.Should().ContainKey("content");
        step.ToolArguments["content"].Should().Be("{{content}}");
        skill.Steps.SelectMany(s => new[] { s.Tool }).Should().NotContain("memory_save");
        skill.Description.Should().Contain("40,000");
    }

    [Fact]
    public async Task ExecutionMiddleware_StructuredToolArguments_ResolvesContentParameter() {
        var gateway = new Mock<IToolExecutionGateway>();
        Mock<IQueryEngine> queryEngine = new();
        Dictionary<string, JsonElement>? captured = null;
        gateway
            .Setup(x => x.ExecuteAsync(
                It.IsAny<string>(),
                It.IsAny<Dictionary<string, JsonElement>>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<ToolProgressCallback?>()))
            .Callback<string, Dictionary<string, JsonElement>, CancellationToken, ToolProgressCallback?>((_, args, _, _) => captured = args)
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
                ["content"] = JsonDocument.Parse("\"元记忆规则A\"").RootElement.Clone()
            }
        };

        await middleware.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None).ConfigureAwait(true);

        captured.Should().NotBeNull();
        captured!.Should().ContainKey("content");
        captured["content"].GetString().Should().Be("元记忆规则A");
        captured.Should().NotContainKey("input");
        context.Result.Should().NotBeNull();
        context.Result!.Success.Should().BeTrue();
    }
}