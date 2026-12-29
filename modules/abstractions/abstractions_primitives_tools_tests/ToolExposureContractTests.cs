namespace CliNodes.Tests;

/// <summary>DSG068 YAML ↔ 代码双向契约：数据源不得漂移，暴露规则必须自洽。</summary>
public sealed class ToolExposureContractTests {
    private static readonly JoinCode.Abstractions.Interfaces.IFileSystem s_fs = new PhysicalFileSystem();

    private static string RepoRoot() {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir)) {
            if (s_fs.FileExists(Path.Combine(dir, "resources", "tools", "tool_exposure.yaml")))
                return dir;
            dir = Path.GetDirectoryName(dir) ?? "";
        }
        throw new InvalidOperationException("找不到仓库根目录（resources/tools/tool_exposure.yaml）");
    }

    private static string ReadText(string path) => s_fs.ReadAllText(path).AsTask().GetAwaiter().GetResult();

    [Fact]
    public void Base_HasExactlyFourPrimaryTools() {
        var registry = BaseToolRegistry.LoadDefault();

        Assert.Equal(["read", "write", "edit", "bash"], registry.All.Select(tool => tool.Id).ToArray());
        Assert.Equal("primary", NodeManifestLoader.LoadBaseFromResources().Tier);
    }

    [Fact]
    public void NodeGroups_TierMatchesDelegates() {
        var index = CliGroupIndex.LoadDefault();

        var plugin = Assert.Single(index.Groups, group => group.Tier == ToolTier.Plugin);
        Assert.Equal("github", plugin.Id);
        Assert.Equal(12, index.Groups.Count(group => group.Tier == ToolTier.Secondary));
    }

    [Fact]
    public void ToolIds_AreGloballyUnique_674() {
        var baseIds = BaseToolRegistry.LoadDefault().All.Select(tool => tool.Id).ToList();
        var cliIds = CliGroupIndex.LoadDefault().Groups.SelectMany(group => group.ToolIds).ToList();
        var all = baseIds.Concat(cliIds).ToList();

        Assert.Equal(674, all.Count);
        Assert.Equal(all.Count, all.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, baseIds.Count);
        Assert.Equal(497, CliGroupIndex.LoadDefault().Groups.Where(g => g.Tier == ToolTier.Secondary).Sum(g => g.ToolIds.Count));
        Assert.Equal(173, CliGroupIndex.LoadDefault().Groups.Where(g => g.Tier == ToolTier.Plugin).Sum(g => g.ToolIds.Count));
    }

    [Fact]
    public void AllToolIds_AreSnakeCase_674() {
        var baseIds = BaseToolRegistry.LoadDefault().All.Select(tool => tool.Id);
        var cliIds = CliGroupIndex.LoadDefault().Groups.SelectMany(group => group.ToolIds);
        var all = baseIds.Concat(cliIds).ToArray();

        // DSG069：工具 id 唯一字符集 —— 小写字母开头，只含小写字母/数字/下划线。
        Assert.All(all, id => Assert.Matches("^[a-z][a-z0-9_]*$", id));
        Assert.DoesNotContain(all, id => id.Contains('-', StringComparison.Ordinal) || id.Contains('/', StringComparison.Ordinal));
    }

    [Fact]
    public void SlashKebabCommands_KeepOriginalNameAsAlias() {
        var yaml = ReadText(Path.Combine(RepoRoot(), "modules", "tools", "cli_nodes", "groups", "slash", "node.yaml"))
            .ReplaceLineEndings("\n");

        foreach (var (canonical, kebab) in new[] {
            ("add_dir", "add-dir"), ("security_review", "security-review"), ("rate_limit_options", "rate-limit-options")
        }) {
            var start = yaml.IndexOf($"  - id: {canonical}\n", StringComparison.Ordinal);
            Assert.True(start >= 0, $"slash/node.yaml 缺少 canonical id {canonical}");
            var next = yaml.IndexOf("\n  - id: ", start + 1, StringComparison.Ordinal);
            var block = next > start ? yaml[start..next] : yaml[start..];
            Assert.Contains($"aliases: [{kebab}]", block, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("- id: add-dir", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void PrimaryIds_NotListedInAnyCliGroup() {
        var cliIds = CliGroupIndex.LoadDefault().Groups.SelectMany(group => group.ToolIds).ToHashSet(StringComparer.Ordinal);

        foreach (var id in BaseToolRegistry.LoadDefault().All.Select(tool => tool.Id))
            Assert.DoesNotContain(id, cliIds);
    }

    [Fact]
    public void ControlTools_LiveInAgentGroup_AndAreHost() {
        var agent = Assert.Single(CliGroupIndex.LoadDefault().Groups, group => group.Id == "agent");
        var controls = new[] { "enter_plan_mode", "exit_plan_mode", "goal_get", "goal_update", "round_gate" };
        var baseIds = BaseToolRegistry.LoadDefault().All.Select(tool => tool.Id).ToHashSet(StringComparer.Ordinal);

        Assert.All(controls, id => {
            Assert.Contains(id, agent.ToolIds);
            Assert.Contains(id, agent.HostToolIds);
            Assert.DoesNotContain(id, baseIds);
        });
    }

    [Fact]
    public void Exposure_TiersAreWellFormed() {
        var manifest = ToolExposureManifest.LoadDefault();
        var primary = manifest.Tiers[ToolTier.Primary];
        var secondary = manifest.Tiers[ToolTier.Secondary];
        var plugin = manifest.Tiers[ToolTier.Plugin];

        Assert.Equal(ToolExposure.Mcp, primary.Exposure);
        Assert.Equal([ToolExposure.Mcp], primary.Allowed);
        Assert.Equal(ToolExposure.Cli, secondary.Exposure);
        Assert.Equal([ToolExposure.Cli, ToolExposure.Mcp], secondary.Allowed);
        Assert.Equal(ToolExposure.Cli, plugin.Exposure);
        Assert.Equal([ToolExposure.Cli], plugin.Allowed);
    }

    [Fact]
    public void Exposure_ProfilesCoverAllProfiles() {
        var profileNames = s_fs.GetFiles(Path.Combine(RepoRoot(), "resources", "profiles"), "*.yaml", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(profileNames, ToolExposureManifest.LoadDefault().Profiles.Keys.OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Exposure_OverridesAreResolvable() {
        var manifest = ToolExposureManifest.LoadDefault();
        var index = CliGroupIndex.LoadDefault();
        var groupIds = index.Groups.Select(group => group.Id).ToHashSet(StringComparer.Ordinal);
        var toolIds = BaseToolRegistry.LoadDefault().All.Select(tool => tool.Id)
            .Concat(index.Groups.SelectMany(group => group.ToolIds))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var profile in manifest.Profiles.Values) {
            foreach (var (key, value) in profile.Overrides) {
                Assert.True(groupIds.Contains(key) || toolIds.Contains(key), $"override key '{key}' 无法解析");
                Assert.True(value is ToolExposure.Mcp or ToolExposure.Cli);
            }
        }
        Assert.Throws<InvalidOperationException>(() =>
            ToolExposureManifest.Parse(MinimalManifest("github: mcp"), "<inline>"));
        var todoPromoted = ToolExposureManifest.Parse(MinimalManifest("todo_write: mcp"), "<inline>");
        Assert.Equal(ToolExposure.Mcp, todoPromoted.Profiles["base"].Overrides["todo_write"]);
        Assert.Throws<InvalidOperationException>(() =>
            ToolExposureManifest.Parse(MinimalManifest("get_plan_status: mcp"), "<inline>"));
    }

    [Fact]
    public void Exposure_CliGroupsAreDeclaredAndEnabled() {
        var manifest = ToolExposureManifest.LoadDefault();
        var groupIds = CliGroupIndex.LoadDefault().Groups.Select(group => group.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var profile in manifest.Profiles.Values) {
            Assert.True(profile.CliGroupsAll || profile.CliGroups.Count > 0);
            Assert.All(profile.CliGroups, id => Assert.Contains(id, groupIds));
        }
    }

    [Fact]
    public void Exposure_McpServeIsDeclared() {
        Assert.Equal(McpServeExposure.All, ToolExposureManifest.LoadDefault().McpServe);
    }

    [Fact]
    public void CliGroupsIndex_MatchesNodeYaml() {
        var index = CliGroupIndex.LoadDefault();
        var groupsRoot = Path.Combine(RepoRoot(), "modules", "tools", "cli_nodes", "groups");
        foreach (var group in index.Groups) {
            var yaml = ReadText(Path.Combine(groupsRoot, group.Id, "node.yaml"));
            var tiers = System.Text.RegularExpressions.Regex.Match(yaml, @"^tier:\s*(\S+)", System.Text.RegularExpressions.RegexOptions.Multiline).Groups[1].Value;
            var pairs = System.Text.RegularExpressions.Regex.Matches(yaml, @"^  - id:\s*(.+?)\n    mode:\s*(\S+)\s*$", System.Text.RegularExpressions.RegexOptions.Multiline)
                .Select(m => (Id: m.Groups[1].Value.Trim().Trim('"'), Mode: m.Groups[2].Value.Trim()))
                .ToArray();
            var toolIds = pairs.Select(p => p.Id).ToArray();
            var hostIds = pairs.Where(p => p.Mode == "host").Select(p => p.Id).ToArray();

            Assert.Equal(tiers, group.Tier == ToolTier.Plugin ? "plugin" : "secondary");
            Assert.Equal(pairs.Length, group.ToolCount);
            Assert.Equal(pairs.Count(p => p.Mode == "local"), group.LocalCount);
            Assert.Equal(pairs.Count(p => p.Mode == "delegate"), group.DelegateCount);
            Assert.Equal(toolIds, group.ToolIds.ToArray());
            Assert.Equal(hostIds, group.HostToolIds.ToArray());
        }
    }

    [Fact]
    public void Exposure_ToolTableCoversAllToolsAndDynamicTools() {
        var manifest = ToolExposureManifest.LoadDefault();
        var index = CliGroupIndex.LoadDefault();
        var allIds = BaseToolRegistry.LoadDefault().All.Select(tool => tool.Id)
            .Concat(index.Groups.SelectMany(group => group.ToolIds))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(674, manifest.Tools.Count);
        Assert.Equal(allIds, manifest.Tools.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray());
        Assert.Equal(["slash_call", "recall_map"], manifest.DynamicTools.Select(tool => tool.Id).ToArray());
        Assert.Equal(ToolExposureGate.OnAiSlashEnabled, manifest.DynamicTools[0].Gate);
        Assert.Equal(ToolExposureGate.OnContextMapPointer, manifest.DynamicTools[1].Gate);
        Assert.All(manifest.DynamicTools, tool => Assert.False(string.IsNullOrWhiteSpace(tool.Summary)));

        var read = manifest.Tools["read"];
        Assert.Equal(ToolExposure.Mcp, read.Channel);
        Assert.Equal(ToolExposureGate.Always, read.Gate);
        Assert.Null(read.Summary);
        Assert.Equal(ToolExposureDelivery.StaticSurface, read.Delivery);
        var diagnose = manifest.Tools["diagnose_error"];
        Assert.Equal(ToolExposure.Cli, diagnose.Channel); // 门控工具必须 cli：静态面不收，走聊天记录追加公告
        Assert.Equal(ToolExposureGate.OnError | ToolExposureGate.WithinTimeWindow, diagnose.Gate);
        Assert.Null(diagnose.WindowSeconds); // 缺省走参数 ToolExposure.GateWindowSeconds
        Assert.False(string.IsNullOrWhiteSpace(diagnose.Summary));
        Assert.Equal(ToolExposureDelivery.HistoryAppend, diagnose.Delivery);
        Assert.All(manifest.Tools.Values, spec => Assert.NotEqual(ToolExposureGate.None, spec.Gate));
        // 门控工具静态面不可见：只出现在 tools 表，不出现在任何 CLI 组解析结果里
        var effective = EffectiveTools.Resolve("base");
        var system = Assert.Single(effective.CliGroups, group => group.Id == "system");
        Assert.Equal(75, system.ToolIds.Count);
        Assert.All(manifest.Tools.Values.Where(spec => spec.Delivery == ToolExposureDelivery.HistoryAppend),
            spec => Assert.DoesNotContain(spec.Id, system.ToolIds));
    }

    [Fact]
    public void Exposure_ToolTableValidation_RejectsMalformedEntries() {
        var manifestText = ReadText(Path.Combine(RepoRoot(), "resources", "tools", "tool_exposure.yaml"))
            .ReplaceLineEndings("\n");

        // always 不可与 on_error 组合
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText,
                "diagnose_error: { channel: cli, gate: [on_error, within_time_window]",
                "diagnose_error: { channel: cli, gate: [always, on_error]"), "<inline>"));
        // 未声明 within_time_window 不得写 window_seconds
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText,
                "read: { channel: mcp, gate: [always] }",
                "read: { channel: mcp, gate: [always], window_seconds: 10 }"), "<inline>"));
        // window_seconds 必须正整数
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText,
                "diagnose_error: { channel: cli, gate: [on_error, within_time_window]",
                "diagnose_error: { channel: cli, gate: [on_error, within_time_window], window_seconds: 0"), "<inline>"));
        // 门控工具必须 cli（静态面不收门控工具）
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText,
                "diagnose_error: { channel: cli, gate: [on_error, within_time_window]",
                "diagnose_error: { channel: mcp, gate: [on_error, within_time_window]"), "<inline>"));
        // 门控工具必须写 summary（追加公告正文）
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText,
                "  diagnose_error: { channel: cli, gate: [on_error, within_time_window], summary: \"分析工具执行失败的错误信息，提供诊断和修复建议\" }\n",
                "  diagnose_error: { channel: cli, gate: [on_error, within_time_window] }\n"), "<inline>"));
        // 常驻工具不得写 summary
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText,
                "read: { channel: mcp, gate: [always] }",
                "read: { channel: mcp, gate: [always], summary: \"常驻工具不写\" }"), "<inline>"));
        // 常驻 mcp 仍只允许 mode: host
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText,
                "get_plan_status: { channel: cli, gate: [always] }",
                "get_plan_status: { channel: mcp, gate: [always] }"), "<inline>"));
        // 门控工具不可被 profile override（静态面不收）
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText, "overrides: {}", "overrides: {diagnose_error: cli}"), "<inline>"));
        // 逐工具表缺一个工具 = 覆盖不完整
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText, "  read: { channel: mcp, gate: [always] }\n", ""), "<inline>"));
        // 未知工具 id
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText, "  read: { channel: mcp, gate: [always] }",
                "  read: { channel: mcp, gate: [always] }\n  no_such_tool: { channel: cli, gate: [always] }"), "<inline>"));
        // 动态工具只能走 mcp 通道
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText, "  slash_call:\n    channel: mcp", "  slash_call:\n    channel: cli"), "<inline>"));
        // 旧 schema_version 必须被拒绝
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText, "schema_version: 3", "schema_version: 2"), "<inline>"));
        Assert.Throws<InvalidOperationException>(() => ToolExposureManifest.Parse(
            ReplaceOrThrow(manifestText, "schema_version: 3", "schema_version: 1"), "<inline>"));
    }

    private static string ReplaceOrThrow(string text, string oldValue, string newValue) {
        Assert.Contains(oldValue, text, StringComparison.Ordinal);
        return text.Replace(oldValue, newValue, StringComparison.Ordinal);
    }

    private static string MinimalManifest(string overrides) => """
        schema_version: 3
        tiers:
          primary:
            exposure: mcp
            allowed: [mcp]
          secondary:
            exposure: cli
            allowed: [cli, mcp]
          plugin:
            exposure: cli
            allowed: [cli]
        profiles:
          base:
            first_prompt:
              cli_groups: all
            overrides: {__OVERRIDES__}
        mcp_serve:
          exposure: all
        """.Replace("__OVERRIDES__", overrides);
}