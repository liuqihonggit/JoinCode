namespace Composition.Tests.Commands;

/// <summary>
/// /tools 命令单元测试 — 覆盖注册表缺失降级/空工具列表/多工具渲染(名称+描述+
/// 必需/可选参数标记)/无参数工具省略参数段
/// <para>IToolRegistry 用 Moq 桩经本地构造 CommandServices 注入(ToolRegistry 为 CommandServices 直接字段)</para>
/// </summary>
[Collection("command-output")]
public sealed class ToolsCommandTest {
    private static ToolInfo CreateTool(
        string name,
        string description = "做某事",
        Dictionary<string, ToolSchemaProperty>? properties = null,
        List<string>? required = null) => new() {
        Name = name,
        Description = description,
        InputSchema = new ToolSchema {
            Properties = properties ?? new Dictionary<string, ToolSchemaProperty>(),
            Required = required ?? [],
        },
    };

    private static (ToolsCommand Command, Mock<IToolRegistry> Registry, ChatCommandContext Context) Arrange(
        IReadOnlyList<ToolInfo>? tools = null,
        bool withRegistry = true,
        string arguments = "") {
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.GetAllToolInfosAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(tools ?? []);

        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
            ToolRegistry = withRegistry ? registry.Object : null,
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new ToolsCommand(), registry, context);
    }

    [Fact]
    public async Task Execute_WithoutRegistry_ShowsUnavailable() {
        var (cmd, registry, context) = Arrange(withRegistry: false);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("工具注册表不可用。");
        output.Should().Contain("jcc tool tree", "空态要给可执行下一步，不能只报错");
        output.Should().Contain("离线查看可发现的工具目录");
        registry.Verify(r => r.GetAllToolInfosAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_EmptyTools_ShowsNoToolsMessage() {
        var (cmd, registry, context) = Arrange(tools: []);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("没有注册的工具。");
        output.Should().Contain("jcc tool tree", "空态要给可执行下一步，不能只报错");
        output.Should().Contain("正确写法:");
        registry.Verify(r => r.GetAllToolInfosAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_WithTools_RendersToolNamesAndDescriptions() {
        var tools = new List<ToolInfo> {
            CreateTool("read_file", "读取文件"),
            CreateTool("write_file", "写入文件"),
        };
        var (cmd, _, context) = Arrange(tools: tools);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 可用工具 (2) ===");
        output.Should().Contain("read_file");
        output.Should().Contain("描述: 读取文件");
        output.Should().Contain("write_file");
        output.Should().Contain("描述: 写入文件");
    }

    [Fact]
    public async Task Execute_ToolWithParameters_MarksRequiredAndOptional() {
        var tools = new List<ToolInfo> {
            CreateTool("search", properties: new Dictionary<string, ToolSchemaProperty> {
                ["pattern"] = new() { Type = "string" },
                ["limit"] = new() { Type = "number" },
            }, required: ["pattern"]),
        };
        var (cmd, _, context) = Arrange(tools: tools);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("参数:");
        output.Should().Contain("- pattern: string (必需)");
        output.Should().Contain("- limit: number (可选)");
    }

    [Fact]
    public async Task Execute_ToolWithoutParameters_OmitsParameterSection() {
        var tools = new List<ToolInfo> { CreateTool("clock", "取时间") };
        var (cmd, _, context) = Arrange(tools: tools);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("clock");
        output.Should().NotContain("参数:", "无参数工具不应渲染参数段");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new ToolsCommand();
        cmd.Name.Should().Be("tools");
        cmd.Usage.Should().Be("/tools [关键词]", "TASK214 起支持关键词过滤，用法需写进元数据");
        cmd.ExposeToMcp.Should().BeTrue();
    }

    // 真机：无参数时 401 个工具全展开 = 2439 行，终端被冲掉，翻回去也找不到要的那个
    [Fact]
    public async Task Execute_ManyToolsWithoutFilter_ShowsGroupOverviewInsteadOfDumpingAll() {
        var tools = Enumerable.Range(1, 25)
            .Select(index => CreateTool($"tool_{index:00}", "做某事", new Dictionary<string, ToolSchemaProperty> {
                ["input"] = new() { Type = "string" },
            }))
            .ToList();
        var (cmd, _, context) = Arrange(tools: tools);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 可用工具 (25) ===");
        output.Should().Contain("按名称前缀分成 1 组", "同名前缀聚成一组，不给 25 个名字");
        output.Should().Contain("tool*(25)");
        output.Should().NotContain("     参数:", "概览阶段不展开参数，参数留给 /tools <完整工具名>");
        output.Should().Contain("/tools <前缀>");
    }

    [Fact]
    public async Task Execute_GroupOverview_ListsBigGroupsAndCountsSingletons() {
        var tools = new List<ToolInfo> {
            CreateTool("search_code"), CreateTool("search_files"), CreateTool("search_graph"),
            CreateTool("git_status"), CreateTool("git_diff"),
            CreateTool("clock"), CreateTool("diff"), CreateTool("bash"), CreateTool("edit"),
            CreateTool("glob"), CreateTool("grep"), CreateTool("read"), CreateTool("write"),
        };
        var (cmd, _, context) = Arrange(tools: tools);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("按名称前缀分成 2 组", "只有 search/git 达到 2 个，其余工具不单独成组");
        output.Should().Contain("search*(3)");
        output.Should().Contain("git*(2)");
        output.Should().NotContain("clock");
        output.Should().Contain("另有 8 个工具各自成组", "单工具前缀只报数量，不占行");
    }

    [Fact]
    public async Task Execute_ManyMatches_ShowsNameListAndPointsToParameters() {
        var tools = Enumerable.Range(1, 20)
            .Select(index => CreateTool($"file_tool_{index:00}", "处理文件", new Dictionary<string, ToolSchemaProperty> {
                ["path"] = new() { Type = "string" },
            }))
            .ToList();
        var (cmd, _, context) = Arrange(tools: tools, arguments: "file");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 匹配「file」的工具 (20 / 20) ===");
        output.Should().NotContain("     参数:", "命中过多时不展开参数");
        output.Should().Contain("file_tool_20", "40 个以内要能列全，别刚看到一半就断");
        output.Should().NotContain("另有", "没有截断就不该出现截断提示");
        output.Should().Contain("看参数: /tools <完整工具名>");
    }

    [Fact]
    public async Task Execute_NameMissButDescriptionHit_KeepsNameListClean() {
        var tools = new List<ToolInfo> {
            CreateTool("search_repo", "扫描仓库"),
            CreateTool("edit", "编辑文件时可按 search 结果定位"),
        };
        var (cmd, _, context) = Arrange(tools: tools, arguments: "search");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 匹配「search」的工具 (1 / 2) ===", "名称命中优先，描述命中不混进名单");
        output.Should().Contain("search_repo");
        output.Should().Contain("另有 1 个工具只在描述里提到「search」");
        output.Should().NotContain("⚙ edit", "描述命中的工具不展开详情");
    }

    [Fact]
    public async Task Execute_TruncatedNameList_AsksToNarrow() {
        var tools = Enumerable.Range(1, 50)
            .Select(index => CreateTool($"file_tool_{index:00}", "处理文件"))
            .ToList();
        var (cmd, _, context) = Arrange(tools: tools, arguments: "file");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("… 另有 10 个未列出", "超过 40 个才截断");
        output.Should().Contain("命中较多，加更精确的关键词收窄");
    }

    [Fact]
    public async Task Execute_FewMatches_StillShowsParameters() {
        var tools = Enumerable.Range(1, 3)
            .Select(index => CreateTool($"file_tool_{index}", "处理文件", new Dictionary<string, ToolSchemaProperty> {
                ["path"] = new() { Type = "string" },
            }))
            .ToList();
        var (cmd, _, context) = Arrange(tools: tools, arguments: "file");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("参数:", "命中少时仍要能直接看到怎么用");
    }
}
