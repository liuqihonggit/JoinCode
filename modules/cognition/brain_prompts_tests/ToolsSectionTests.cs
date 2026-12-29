namespace Core.Tests.Prompts;

/// <summary>
/// ToolsSection 单元测试 —— 锁定「提示词只推荐真被声明的工具」这条契约（ADR 0157 步骤 8）。
/// <para>旧版断言的是「不要滥用 bash」双向压制；首轮 tools 已砍到 base.yaml 的 4 个后，
/// 更致命的错误是提示词让你用清单里根本没有的工具，故断言改为对齐 base.yaml 与 CLI 发现通道。</para>
/// </summary>
public sealed class ToolsSectionTests {
    [Fact]
    public void GetContent_OnlyRecommendsDeclaredBaseTools() {
        var content = ToolsSection.GetContent();

        content.Should().NotBeNull();
        // base.yaml 里真实存在的 3 个文件工具必须被推荐；名字用运行时注册名（read/write/edit）
        content.Should().Contain("使用 read 读取文件");
        content.Should().Contain("使用 edit 做局部修改");
        content.Should().Contain("使用 write 创建或整体覆写文件");
    }

    [Fact]
    public void GetContent_DoesNotRecommendUndeclaredTools() {
        var content = ToolsSection.GetContent();

        // Glob / Grep / TodoWrite 已不在首轮 tools 字段里，再推荐就是让模型调用不存在的接口
        content.Should().NotContain("Glob");
        content.Should().NotContain("Grep");
        content.Should().NotContain("TodoWrite");
    }

    [Fact]
    public void GetContent_DescribesCliDiscoveryChannel() {
        var content = ToolsSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("jcc tool tree", "全量发现入口");
        content.Should().Contain("jcc tool find", "关键词搜索");
        content.Should().Contain("jcc tool call", "进程隔离执行");
    }

    /// <summary>全前台（ADR 0253）：总开关打开时执行图例切到全前台版本，不再出现「万物皆后台」。</summary>
    [Fact]
    public void GetContent_AllForeground_SwitchesExecutionLegend() {
        var envName = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default
            .Flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.AllForeground)].Env;
        using var scope = EnvVarScope.Set(envName, "1");

        var content = ToolsSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("本次运行采用“全前台”");
        content.Should().NotContain("本次运行采用“万物皆后台”");
    }

    [Fact]
    public void GetContent_ListsEveryGroupExeWithItsBlurb() {
        var content = ToolsSection.GetContent();
        var index = CliGroupIndex.LoadDefault();

        // 提示词的价值都在这一段：模型首轮看不到这些工具，只有看到「有个 exe 叫这个名字、
        // 它是管什么的」才会想到去 `<exe> -h`。任何一个组漏写，那个组就等于对模型不存在。
        // 开机预检开启且有结论时，缺失可执行文件的组会被隐藏（本机没构建产物就不该提示模型去调）。
        var snapshot = JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.CliPreflightEnabled
            && JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.CliPreflightPromptCatalogEnabled
            && CliPreflightCatalog.Current.IsConclusive
                ? CliPreflightCatalog.Current
                : null;
        var expected = index.Groups
            .Where(group => snapshot?.Find(group.Id) is not { Availability: CliGroupAvailability.Missing })
            .ToArray();

        content.Should().NotBeNull();
        foreach (var group in expected) {
            content.Should().Contain(group.Exe, $"分组 {group.Id} 的 exe 未出现在提示词里");
            content.Should().Contain(group.Blurb, $"分组 {group.Id} 的定位说明未出现在提示词里");
        }
        // ADR 0266：提示词反映的是生效 CLI 面（门控隐藏/升 mcp 后的工具不计数），不是索引静态工具数。
        var visibleToolCount = EffectiveTools.ResolveCurrent().CliGroups.Sum(group => group.ToolIds.Count);
        content.Should().Contain($"分装在 {expected.Length} 个独立 exe 里（共 {visibleToolCount} 个工具",
            "总量与分组数必须与生效 CLI 面一致，不能写成写死的 540+");
    }

    /// <summary>开机预检-提示词目录子开关：开 → 展示当前平台可执行名（Windows .exe / Unix 无后缀）；关 → 回退静态基名。</summary>
    [Fact]
    public void GetContent_PreflightPromptCatalogSwitch_ControlsPlatformExecutableName() {
        var snapshot = CliPreflightCatalog.Current;
        if (!snapshot.IsConclusive) return; // 裸宿主无工具产物：预检无结论，回退静态目录属预期

        var onContent = ToolsSection.GetContent();
        onContent.Should().Contain(CliGroupLocator.ExecutableName("jcc-tool-file"));

        var envName = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default
            .Flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.CliPreflightPromptCatalog)].Env;
        using var scope = EnvVarScope.Set(envName, "0");
        var offContent = ToolsSection.GetContent();
        offContent.Should().Contain("jcc-tool-file", "关闭子开关后仍按 cli_groups.yaml 静态列目录");
        if (OperatingSystem.IsWindows())
            offContent.Should().Contain("（jcc-tool-file，", "关闭后不使用平台后缀名");
    }

    [Fact]
    public void GetContent_ListsEveryAlwaysRegisteredTool() {
        var content = ToolsSection.GetContent();
        var registry = BaseToolRegistry.LoadDefault();

        content.Should().NotBeNull();
        // 首轮 tools 字段里的工具必须在提示词里逐个点名。少一个，模型就把它当不存在；
        // 基础工具不在 CLI 目录树里，没有第二条发现通道。
        foreach (var tool in registry.All) {
            content.Should().Contain(tool.Id, $"基础工具 {tool.Id} 未出现在首轮提示词");
        }
        content.Should().Contain($"始终注册的工具（共 {registry.Count} 个");
    }

    [Fact]
    public void GetContent_TeachesOnDemandHelpInsteadOfDumpingIt() {
        var content = ToolsSection.GetContent();

        content.Should().NotBeNull();
        // 说明书是「按需读」的：先把索引/关键词检索/单工具参数三层入口说清，
        // 否则模型要么不知道查什么，要么把 5 KB 帮助整段塞进上下文。
        content.Should().Contain("-h");
        content.Should().Contain("不要预先整段读");
        content.Should().Contain("jcc tool call");
    }

    [Fact]
    public void GetContent_RestrictedDomain_ListsOnlyGroupsWithVisibleTools() {
        using var scope = PromptToolGroupScope.Enter(null, new CliToolScopeSnapshot { AllowedTools = ["directory_list"] });

        var content = ToolsSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("jcc-tool-file", "directory_list 属于 file 组");
        content.Should().NotContain("jcc-tool-git", "git 组没有授权工具，不能出现在首轮目录");
        content.Should().Contain("按当前 agent 工具域裁剪");
    }

    [Fact]
    public void GetContent_EmptyDomainIntersection_HidesAllGroups() {
        using var scope = PromptToolGroupScope.Enter(null, new CliToolScopeSnapshot {
            AllowedTools = ["__no_tools_permitted__"]
        });

        var content = ToolsSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("工具域内没有独立 CLI 工具组");
        content.Should().NotContain("jcc-tool-file");
    }

    [Fact]
    public void GetContent_DenyOnly_KeepsOtherGroupsVisible() {
        using var scope = PromptToolGroupScope.Enter(null, new CliToolScopeSnapshot { DeniedTools = ["commit"] });

        var content = ToolsSection.GetContent();

        content.Should().NotBeNull();
        content.Should().Contain("jcc-tool-file");
        content.Should().Contain("jcc-tool-git", "只禁 commit 时 git 组其它工具仍可用");
        content.Should().Contain("按当前 agent 工具域裁剪");
    }

    [Fact]
    public void GetContent_RetiresTwoPhaseToolGroupsProtocol() {
        var content = ToolsSection.GetContent();

        // tool_search / list_groups / map[...] 三级下钻已随 tool_groups 一起退役
        content.Should().NotContain("list_groups");
        content.Should().NotContain("tool_search");
    }
}
