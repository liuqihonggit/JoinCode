namespace CliNodes.Tests;

/// <summary>
/// 基础工具 YAML 注册契约 — 锁定「首轮 tools 恒为 4 个」防 466KB 巨型请求复活。
/// 回归形态见 ToolKindDefaultGuardTests.cs:10。
/// </summary>
public sealed class BaseToolRegistryTests {
    [Fact]
    public void LoadDefault_FromEmbeddedResource_RegistersOnlyNinePrimaryTools() {
        var registry = BaseToolRegistry.LoadDefault();

        // DSG068：首轮 tools 字段固定只有 4 个一级工具（read/write/edit/bash）；
        // 内部工具（plan/goal/round_gate 等）全部下沉到二级 CLI 组，由 tool_exposure.yaml 决定是否升 mcp。
        Assert.Equal(9, registry.Count);
        Assert.Equal(new[] { "read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools" },
            registry.All.Select(tool => tool.Id).ToArray());
    }

    [Fact]
    public void LoadDefault_RoundGateIsMovedToSecondaryAgentGroup() {
        // 回归：round_gate 不再挤占首轮 tools；它必须仍登记在 agent 二级组清单里，不漏工具。
        Assert.DoesNotContain(BaseToolRegistry.LoadDefault().All, tool => tool.Id == "round_gate");
        var agent = Assert.Single(CliGroupIndex.LoadDefault().Groups, group => group.Id == "agent");
        Assert.Contains("round_gate", agent.ToolIds);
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

        Assert.Equal(9, definitions.Count);
        var read = Assert.Single(definitions, d => d.Name == "FileRead");
        // 描述 = 摘要 + 执行位标签（ADR 0220）：摘要讲"做什么"，标签讲"会不会等"。
        Assert.StartsWith("读取指定路径的文件内容，可按行偏移与行数限制截取", read.Description, StringComparison.Ordinal);
        Assert.Contains("执行位：sync", read.Description, StringComparison.Ordinal);
        Assert.Contains("file_path", read.Schema.Required);
        Assert.DoesNotContain("offset", read.Schema.Required);
        Assert.Equal("string", read.Schema.Properties["file_path"].Type);
        // offset 与运行时校验（1-based，ValidateRange(offset, 1, ...)）一致：默认值写成 0 会让照抄默认值的模型必然报错。
        Assert.Equal("1", read.Schema.Properties["offset"].Default);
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
