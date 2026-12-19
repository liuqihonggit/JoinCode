namespace CliNodes.Tests;

/// <summary>
/// 基础工具 YAML 注册契约 — 锁定「首轮 tools 恒为 4 个」防 466KB 巨型请求复活。
/// 回归形态见 ToolKindDefaultGuardTests.cs:10。
/// </summary>
public sealed class BaseToolRegistryTests {
    [Fact]
    public void LoadDefault_FromEmbeddedResource_RegistersBaseAndAgentInternalTools() {
        var registry = BaseToolRegistry.LoadDefault();

        // 前 4 个是文件/bash 基础工具；后 6 个是 Agent 内部工具，依赖活会话/目标状态/轮次闸门会话，
        // 必须每轮注册进 tools 字段。id 用内核运行时的 [EnumValue] 名，写成驼峰会一条都匹配不上。
        Assert.Equal(10, registry.Count);
        Assert.Equal(new[] { "read", "write", "edit", "bash" },
            registry.All.Take(4).Select(tool => tool.Id).ToArray());
        Assert.Equal(new[] { "enter_plan_mode", "exit_plan_mode", "goal_get", "goal_update", "goal_graph_define", "round_gate" },
            registry.All.Skip(4).Select(tool => tool.Id).ToArray());
    }

    [Fact]
    public void LoadDefault_RoundGateIsListed_RoundGateSectionRequiresIt() {
        // 回归：闸门提示词要求模型收尾前调用 round_gate，工具却不在首轮 tools 里 ——
        // 交互式会话每轮被拦满上限后强制结束（真机复现 6 次）。
        Assert.Contains(BaseToolRegistry.LoadDefault().All, tool => tool.Id == "round_gate");
    }

    [Fact]
    public void LoadDefault_AllToolsAreHostImplemented_NoExeDeclared() {
        var registry = BaseToolRegistry.LoadDefault();

        Assert.All(registry.All, tool => Assert.True(tool.IsBaseTool, $"基础工具 '{tool.Id}' 不应声明 exe"));
        Assert.All(registry.All, tool => Assert.Null(tool.Exe));
    }

    [Fact]
    public void ToToolDefinitions_SchemaCarriesRequiredParametersNotPrompts() {
        var registry = BaseToolRegistry.LoadDefault();

        var definitions = registry.ToToolDefinitions();

        Assert.Equal(10, definitions.Count);
        var read = Assert.Single(definitions, d => d.Name == "FileRead");
        // 描述 = 摘要 + 执行位标签（ADR 0220）：摘要讲"做什么"，标签讲"会不会等"。
        Assert.StartsWith("读取指定路径的文件内容，可按行偏移与行数限制截取", read.Description, StringComparison.Ordinal);
        Assert.Contains("执行位：sync", read.Description, StringComparison.Ordinal);
        Assert.Contains("file_path", read.Schema.Required);
        Assert.DoesNotContain("offset", read.Schema.Required);
        Assert.Equal("string", read.Schema.Properties["file_path"].Type);
        Assert.Equal("0", read.Schema.Properties["offset"].Default);
    }

    [Fact]
    public void ToToolDefinitions_EveryBaseToolCarriesExecutionLabel() {
        var registry = BaseToolRegistry.LoadDefault();
        var policy = ToolExecutionPolicyDefaults.Current;

        var definitions = registry.ToToolDefinitions();

        // 模型可见面必须逐个带执行位（ADR 0220）—— 少一个，那个工具的"会不会卡住"就只能靠撞。
        Assert.All(definitions, definition => {
            Assert.Contains("执行位：", definition.Description, StringComparison.Ordinal);
            var descriptor = Assert.Single(registry.All, tool => tool.Name == definition.Name);
            var expected = ToolExecutionClassText.Token(policy.ResolveByToolId(descriptor.Id).Execution);
            Assert.Contains($"执行位：{expected}", definition.Description, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ToToolDefinitions_RetryDeclarationMatchesPolicyLabel() {
        var registry = BaseToolRegistry.LoadDefault();
        var policy = ToolExecutionPolicyDefaults.Current;

        var definitions = registry.ToToolDefinitions();

        // DSG066 L7：模型可见的 retry 说明必须与 tool_execution.yaml 的 retry 声明同源 ——
        // 声明了 transient 的工具写「重试：瞬态失败自动重试」，没声明的写「重试：不自动重试」，不让模型猜。
        Assert.All(definitions, definition => {
            var descriptor = Assert.Single(registry.All, tool => tool.Name == definition.Name);
            var resolution = policy.ResolveByToolId(descriptor.Id);
            var expected = resolution.Retry == ToolRetryPolicy.Transient ? "重试：瞬态失败自动重试" : "重试：不自动重试";
            Assert.Contains(expected, definition.Description, StringComparison.Ordinal);
            if (resolution.Retry == ToolRetryPolicy.Transient) {
                // DSG066 P6：声明可重试的工具必须同时把「本次可控」的协议控制键摆给模型看。
                Assert.Contains("_retry", definition.Description, StringComparison.Ordinal);
                Assert.Contains("_retry_max_attempts", definition.Description, StringComparison.Ordinal);
            }
        });
    }

    [Fact]
    public void Get_ById_ReturnsDescriptor() {
        var registry = BaseToolRegistry.LoadDefault();

        Assert.Equal("Bash", registry.Get("bash")?.Name);
        Assert.Null(registry.Get("not_exist"));
    }

    [Fact]
    public void FromManifest_DuplicateId_ThrowsWithClearMessage() {
        var manifest = new BaseToolManifest {
            Tools = [
                MakeTool("dup"),
                MakeTool("dup")
            ]
        };

        var ex = Assert.Throws<InvalidOperationException>(() => BaseToolRegistry.FromManifest(manifest));
        Assert.Contains("重复工具 id 'dup'", ex.Message);
    }

    [Fact]
    public void ParseBase_BaseToolDeclaringExe_IsRejected() {
        const string yaml = """
            version: 1
            tools:
              - id: rogue
                name: Rogue
                summary: 不应作为基础工具
                exe: rogue.exe
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => NodeManifestLoader.LoadBaseFromText(yaml, "probe.yaml"));
        Assert.Contains("不得声明 exe", ex.Message);
    }

    [Fact]
    public void ParseBase_EmptyTools_IsRejected() {
        const string yaml = """
            version: 1
            tools: []
            """;

        Assert.Throws<InvalidOperationException>(() => NodeManifestLoader.LoadBaseFromText(yaml, "empty.yaml"));
    }

    private static CliToolDescriptor MakeTool(string id) =>
        new() { Id = id, Name = id, Summary = "probe" };
}
