namespace Core.Prompts.Sections;

/// <summary>
/// 工具使用部分 —— 首轮只声明 <c>resources/tools/base.yaml</c> 里的 4 个基础工具（ADR 0157 步骤 8），
/// 其余能力是独立 CLI 工具节点，由 LLM 用 bash 按需调用。
/// <para>本段文案由 <see cref="BaseToolRegistry"/> 与 <see cref="CliGroupIndex"/> 驱动：前者决定推荐哪些
/// 首轮工具，后者决定列出哪些 exe。两者都是生成物，提示词里不手写任何工具名或组名 ——
/// 手写清单必然漂移成「提示词让你用一个根本不存在的命令」或「新加的组模型永远发现不了」。</para>
/// <para>静态文案见 <c>resources/prompts/sections/tools/tools.yml</c>；C# 只负责按生成物拼条目。</para>
/// </summary>
[PromptSection(Name = "tools")]
public static class ToolsSection {
    /// <summary>
    /// 获取工具使用部分的提示词内容。根据 base.yaml 的实际声明拼接工具使用指导。
    /// </summary>
    /// <returns>工具使用指导文本。</returns>
    public static string? GetContent() {
        var policy = ToolExecutionPolicyDefaults.Current;
        var effective = ResolveEffective();
        var mcpIds = effective.Mcp.Select(tool => tool.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var items = new List<string>();

        var direct = new List<string>();
        if (mcpIds.Contains(FileToolNameEnumConstants.FileRead))
            direct.Add(SectionResources.RenderBlock("tools", "read_directive",
                ("file_read", FileToolNameEnumConstants.FileRead)));
        if (mcpIds.Contains(FileToolNameEnumConstants.FileEdit))
            direct.Add(SectionResources.RenderBlock("tools", "edit_directive",
                ("file_edit", FileToolNameEnumConstants.FileEdit)));
        if (mcpIds.Contains(FileToolNameEnumConstants.FileWrite))
            direct.Add(SectionResources.RenderBlock("tools", "write_directive",
                ("file_write", FileToolNameEnumConstants.FileWrite)));
        if (direct.Count > 0) {
            // 一条 item 内含多行：逐行 AddRange 会被外层统一加 “ - ” 前缀，渲染成 “ -   - xxx” 的双项目符号。
            items.Add(SectionResources.Block("tools", "direct_intro") + Environment.NewLine
                + string.Join(Environment.NewLine, direct.Select(line => "   - " + line)));
        }

        items.Add(SectionResources.Block("tools",
            JccExecutionMode.ForegroundTools ? "execution_legend_all_foreground"
            : JccFeatureFlags.AllBackgroundEnabled ? "execution_legend_all_background" : "execution_legend"));
        AddAlwaysRegisteredTools(items, effective.Mcp, policy);

        if (mcpIds.Contains("bash")) {
            items.Add(SectionResources.Block("tools", "bash_directive"));
        }

        AddGroupCatalog(items, effective, policy);
        items.Add(SectionResources.Block("tools", "usage_rules"));
        items.Add(SectionResources.Block("tools", "find_hint"));
        items.Add(SectionResources.Block("tools", "explore_once"));
        items.Add(SectionResources.Block("tools", "coverage_note"));
        items.Add(SectionResources.Block("tools", "prefer_cli"));
        items.Add(SectionResources.Block("tools", "delete_safety"));
        items.Add(SectionResources.Block("tools", "parallel_note"));

        var result = new System.Text.StringBuilder();
        result.AppendLine(SectionResources.Block("tools", "title"));
        foreach (var item in items) {
            result.AppendLine($" - {item}");
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>按当前 profile + 启用组 + 开关解析生效工具视图（DSG068 唯一入口）。</summary>
    private static EffectiveTools ResolveEffective() {
        var profileName = PromptToolGroupScope.ProfileName ?? ToolExposureContext.ProfileName;
        return EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(), profileName, PromptToolGroupScope.Enabled, null);
    }

    /// <summary>
    /// 追加「本轮 tools 字段里到底有哪些工具」的清单 —— 必须逐个列出，不能只举几个例子。
    /// <para>清单直接取 <see cref="EffectiveTools.Mcp"/>：一级 4 个 + 当前 profile 通过 overrides
    /// 升为 mcp 的二级/三级工具（DSG068 D3）。</para>
    /// </summary>
    private static void AddAlwaysRegisteredTools(
        List<string> items, IReadOnlyList<EffectiveTool> tools, ToolExecutionPolicy policy) {
        var lines = tools.Select(tool =>
            $"   - {tool.Id}（{tool.Name}）— {tool.Summary}{ExecutionToken(policy, tool.Id)}");
        items.Add(SectionResources.RenderBlock("tools", "always_registered_intro",
            ("count", tools.Count.ToString(CultureInfo.InvariantCulture)))
            + Environment.NewLine
            + string.Join(Environment.NewLine, lines));
    }

    /// <summary>单个工具的执行位标签 —— bounded 直接带预算，避免模型只知道“有界”却不知道等多久；声明重试的工具追加〔重试〕。</summary>
    private static string ExecutionToken(ToolExecutionPolicy policy, string toolId) {
        var resolution = policy.ResolveByToolId(toolId);
        return ToolExecutionClassText.InlineTag(resolution) + ToolExecutionClassText.RetryInlineTag(resolution);
    }

    /// <summary>
    /// 追加「有哪些 exe」的目录段落 —— 一条 item 内含多行，避免逐行加前缀把缩进撑成五层。
    /// <para>没有索引（资源缺失或生成失败）时退化为一句指引，而不是让提示词里出现一个空的清单标题：
    /// 空标题会让模型以为「没有工具可用」。</para>
    /// <para>TASK100 S6：组清单按当前 profile 的 <c>tool-groups</c> 消费点裁剪。此前这里恒列全部 13 组，
    /// 于是「profile 关掉 github 组」只关了 CLI 侧，模型仍被告知有它 —— 提示词是这些 exe 的唯一入口，
    /// 不裁就等于没关。数字（组数/工具数/隔离数）按裁剪后的集合重算：留着全量数字会与行数自相矛盾。</para>
    /// </summary>
    private static void AddGroupCatalog(List<string> items, EffectiveTools effective, ToolExecutionPolicy policy) {
        var index = CliGroupIndex.LoadDefault();
        if (index.GroupCount == 0) {
            items.Add(SectionResources.Block("tools", "index_missing"));
            return;
        }

        var matcher = new CliToolScopeMatcher(PromptToolGroupScope.Domain);
        var restricted = matcher.HasRestriction;

        // effective.CliGroups 已按 profile 启用组 ∩ first_prompt.cli_groups ∩ 未升 mcp 过滤完毕。
        var candidateGroups = effective.CliGroups
            .Where(group => matcher.CountVisible(group.ToolIds) > 0)
            .OrderBy(group => group.Id, StringComparer.Ordinal)
            .ToArray();

        // 开机预检（默认开启）：只列当前机器真实可用的组，并展示当前平台的可执行名（Windows 带 .exe，macOS/Linux 无后缀）。
        // 快照进程内算一次、逐轮不变，所以提示词内容在会话内稳定；预检无结论（全缺失 = 宿主没带产物）时回退静态全列。
        var preflight = ActivePreflight();
        var groups = FilterByPreflight(candidateGroups, preflight);
        if (groups.Length == 0) {
            // 「全被预检隐藏」「配置/授权裁剪」「索引缺失」是三件事，提示词里不能混成一句。
            items.Add(SectionResources.Block("tools", EmptyCatalogBlock(preflight, candidateGroups.Length, restricted)));
            return;
        }

        if (restricted) {
            var visibleCount = groups.Sum(group => matcher.CountVisible(group.ToolIds));
            var restrictedHeader = SectionResources.RenderBlock("tools", "restricted_header",
                ("group_count", groups.Length.ToString(CultureInfo.InvariantCulture)),
                ("visible_count", visibleCount.ToString(CultureInfo.InvariantCulture)));
            var restrictedLines = groups
                .Select(group => $"   - {group.Id}（{ExeLabel(group)}，可见 {VisibleCount(group)} 个）{ExecutionSummary(group, policy, matcher)}{group.Blurb}");
            items.Add(restrictedHeader + Environment.NewLine + string.Join(Environment.NewLine, restrictedLines));
            return;
        }

        var toolCount = groups.Sum(group => group.ToolIds.Count);
        var isolatedCount = groups.Sum(group => group.IsolatedCount);
        var header = SectionResources.RenderBlock("tools", "normal_header",
            ("group_count", groups.Length.ToString(CultureInfo.InvariantCulture)),
            ("tool_count", toolCount.ToString(CultureInfo.InvariantCulture)),
            ("isolated_count", isolatedCount.ToString(CultureInfo.InvariantCulture)));
        var lines = groups
            .Select(group => $"   - {group.Id}（{ExeLabel(group)}，{group.ToolIds.Count} 个）{ExecutionSummary(group, policy)}{group.Blurb}");

        items.Add(header + Environment.NewLine + string.Join(Environment.NewLine, lines));

        int VisibleCount(EffectiveCliGroup group) => matcher.CountVisible(group.ToolIds);
        string ExeLabel(EffectiveCliGroup group) => preflight?.Find(group.Id) is { IsUsable: true } probe
            ? probe.ExecutableName
            : group.Exe;
    }

    /// <summary>
    /// 一组的执行位分布 —— 单一档位只写档位名，混合档位写各档计数。
    /// <para>逐工具罗列会让组目录膨胀十倍；分布足以回答"这一组里有多少会把回合卡住"，
    /// 具体某个工具用 <c>&lt;exe&gt; &lt;工具名&gt; -h</c> 精确查看（帮助里已带执行位与预算）。</para>
    /// </summary>
    private static string ExecutionSummary(
        EffectiveCliGroup group, ToolExecutionPolicy policy, CliToolScopeMatcher? matcher = null) {
        if (group.ToolIds.Count == 0) {
            return string.Empty;
        }

        var counts = new int[4];
        foreach (var toolId in group.ToolIds.Where(id => matcher is null || !matcher.HasRestriction || matcher.IsVisible(id))) {
            counts[(int)policy.Resolve(group.Id, toolId).Execution]++;
        }

        var present = new List<(ToolExecutionClass Class, int Count)>(4);
        for (var i = 0; i < counts.Length; i++) {
            if (counts[i] > 0) {
                present.Add(((ToolExecutionClass)i, counts[i]));
            }
        }

        if (present.Count == 0) {
            return string.Empty;
        }

        return present.Count == 1
            ? $"〔{ToolExecutionClassText.Token(present[0].Class)}〕"
            : "〔" + string.Join(" / ", present.Select(item => $"{ToolExecutionClassText.Token(item.Class)} {item.Count}")) + "〕";
    }

    /// <summary>预检结果仅在总开关与提示词目录子开关都开、且快照有结论时生效；否则回退静态目录。</summary>
    private static CliPreflightSnapshot? ActivePreflight() {
        var snapshot = FeatureFlagCatalog.GetBool(JccFeatureFlag.CliPreflight)
            && FeatureFlagCatalog.GetBool(JccFeatureFlag.CliPreflightPromptCatalog)
                ? CliPreflightCatalog.Current
                : null;
        return snapshot is { IsConclusive: true } ? snapshot : null;
    }

    private static EffectiveCliGroup[] FilterByPreflight(EffectiveCliGroup[] candidates, CliPreflightSnapshot? preflight) =>
        preflight is null
            ? candidates
            : candidates.Where(group => preflight.Find(group.Id) is not { Availability: CliGroupAvailability.Missing }).ToArray();

    private static string EmptyCatalogBlock(CliPreflightSnapshot? preflight, int candidateCount, bool restricted) =>
        preflight is not null && candidateCount > 0
            ? "preflight_empty"
            : restricted ? "restricted_empty" : "profile_empty";

    /// <summary>
    /// 创建工具使用 Section 实例（内容缓存）。
    /// </summary>
    /// <returns>工具使用 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("tools", GetContent);
}
