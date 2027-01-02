namespace Host.Tests.Cli;

/// <summary>
/// ConsoleOutput 集合串行化护栏 — 防止进程级 Console 全局态（SetOut/SetIn/TerminalHelper.SetOut）
/// 与并行测试互相污染（2027-01 CI 偶发 StringWriter.Write 失败根因：仅同集合串行不够，
/// 未标记类会在重定向窗口内写 Console.Out；集合须 DisableParallelization 且所有改写类必须入集合）。
/// </summary>
public sealed class ConsoleOutputSerializationGuardTests
{
    [Fact]
    public void CollectionDefinition_DisablesParallelization()
    {
        var definition = typeof(Core.Tests.ChatCommands.ConsoleOutputCollectionDefinition);
        var attribute = definition.GetCustomAttributes(typeof(CollectionDefinitionAttribute), inherit: false)
            .OfType<CollectionDefinitionAttribute>()
            .SingleOrDefault();

        attribute.Should().NotBeNull("ConsoleOutput 集合必须有 [CollectionDefinition]");
        if (attribute is null) return;
        attribute.DisableParallelization.Should().BeTrue(
            "必须隔离 Console.Out/In 全局态，避免其他并行 collection 在重定向窗口内写入已释放 StringWriter");
    }

    [Theory]
    [InlineData("CliEventConsumerQueryIdTests")]
    [InlineData("CliEventConsumerSessionIdTests")]
    [InlineData("CliEventConsumerSystemNoticeTests")]
    [InlineData("AdvisorCommandTests")]
    [InlineData("AssistantCommandTests")]
    [InlineData("ExitCommandTests")]
    [InlineData("TerminalHelperRealOutTests")]
    [InlineData("GoalCommandExtraArgsTests")]
    [InlineData("McpCommandTests")]
    [InlineData("ExecuteCommandTests")]
    [InlineData("MobileCommandTests")]
    [InlineData("PluginCommandTests")]
    [InlineData("RewindCommandTests")]
    [InlineData("SessionCommandTests")]
    [InlineData("StatusCommandTests")]
    [InlineData("TrustCommandTests")]
    [InlineData("VoiceCommandTests")]
    [InlineData("WorktreeCommandTests")]
    [InlineData("CliArgParseErrorOutputTests")]
    [InlineData("CliHelpTopicsTests")]
    [InlineData("TerminalHelperGateRoutingTests")]
    [InlineData("ConsoleActorDrainTests")]
    [InlineData("NonInteractivePromptStepTests")]
    public void ConsoleMutatingTestClass_IsInConsoleOutputCollection(string typeName)
    {
        var type = typeof(ConsoleOutputSerializationGuardTests).Assembly.GetTypes()
            .SingleOrDefault(t => t.IsClass && t.Name == typeName);

        type.Should().NotBeNull($"Host.Tests 缺少测试类 {typeName}");
        if (type is null) return;
        // xUnit 2.9 的 CollectionAttribute 未公开集合名属性，从 CustomAttributeData 读取构造入参。
        type.GetCustomAttributesData()
            .Where(d => d.AttributeType == typeof(CollectionAttribute))
            .Any(d => d.ConstructorArguments.Count == 1
                && d.ConstructorArguments[0].Value as string == "ConsoleOutput")
            .Should().BeTrue($"{typeName} 会改写进程级 Console 状态，必须加入 [Collection(\"ConsoleOutput\")] 串行隔离");
    }
}
