namespace CliNodes.Tests;

/// <summary>DSG068 运行时语义 — EffectiveTools 是四个消费方唯一的暴露计算入口。</summary>
public sealed class EffectiveToolsTests {
    private static string Yaml(string overrides = "{}", string cliGroups = "all", string mcpServe = "all") => $"""
        schema_version: 1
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
              cli_groups: {cliGroups}
            overrides: {overrides}
        mcp_serve:
          exposure: {mcpServe}
        """;

    private static EffectiveTools ResolveInline(string overrides = "{}", string cliGroups = "all", string mcpServe = "all") {
        var manifest = ToolExposureManifest.Parse(Yaml(overrides, cliGroups, mcpServe), "<inline>");
        return EffectiveTools.Resolve(manifest, "base", overrideEnabled: true);
    }

    [Fact]
    public void Resolve_DefaultBase_McpIsExactlyFour() {
        var effective = EffectiveTools.Resolve("base");

        Assert.Equal(["read", "write", "edit", "bash"], effective.Mcp.Select(tool => tool.Id).ToArray());
        Assert.All(effective.Mcp, tool => Assert.Equal(ToolTier.Primary, tool.Tier));
        Assert.All(effective.Mcp, tool => Assert.Equal(ToolExposure.Mcp, tool.Exposure));
    }

    [Fact]
    public void Resolve_DefaultBase_NoMcpToolInCliGroups() {
        var effective = EffectiveTools.Resolve("base");
        var mcpIds = effective.Mcp.Select(tool => tool.Id).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(13, effective.CliGroups.Count);
        Assert.Equal(664, effective.CliGroups.Sum(group => group.ToolIds.Count));
        Assert.Equal(383, effective.CliGroups.Sum(group => group.IsolatedCount));
        Assert.DoesNotContain(effective.CliGroups.SelectMany(group => group.ToolIds), mcpIds.Contains);
    }

    [Fact]
    public void Resolve_OverrideTool_PromotesToMcp() {
        var effective = ResolveInline(overrides: "{round_gate: mcp}");

        Assert.Equal(["read", "write", "edit", "bash", "round_gate"],
            effective.Mcp.Select(tool => tool.Id).ToArray());
        var agent = Assert.Single(effective.CliGroups, group => group.Id == "agent");
        Assert.DoesNotContain("round_gate", agent.ToolIds);
        Assert.Equal(77, agent.ToolIds.Count);
        Assert.Equal(ToolExposure.Mcp, effective.ExposureOf("round_gate"));
    }

    [Fact]
    public void Resolve_OverrideGroup_PromotesOnlyHostMembers() {
        var index = CliGroupIndex.LoadDefault();
        var agentIndex = Assert.Single(index.Groups, group => group.Id == "agent");
        var hostCount = agentIndex.HostToolIds.Count;

        var effective = ResolveInline(overrides: "{agent: mcp}");

        Assert.Equal(52, hostCount); // agent 组 78 = local 26 + host 52（含 todo 三件套）
        Assert.Equal(56, effective.Mcp.Count); // 4 个一级 + 52 个 agent host 成员
        var agent = Assert.Single(effective.CliGroups, group => group.Id == "agent");
        Assert.Equal(26, agent.ToolIds.Count);
        Assert.All(agent.ToolIds, id => Assert.Equal(ToolExposure.Cli, effective.ExposureOf(id)));
        Assert.All(agentIndex.HostToolIds, id => Assert.Equal(ToolExposure.Mcp, effective.ExposureOf(id)));
    }

    [Fact]
    public void Resolve_OverrideLocalTool_Throws() {
        var ex = Assert.Throws<InvalidOperationException>(() => ResolveInline(overrides: "{get_plan_status: mcp}"));
        Assert.Contains("get_plan_status", ex.Message);
    }

    [Fact]
    public void Resolve_OverrideTodoTools_ToMcp_IsAllowedAfterHostMigration() {
        var effective = ResolveInline(overrides: "{todo_write: mcp, todo_list: mcp, todo_update: mcp}");

        Assert.Equal(["read", "write", "edit", "bash", "todo_write", "todo_list", "todo_update"],
            effective.Mcp.Select(tool => tool.Id).ToArray());
        var agent = Assert.Single(effective.CliGroups, group => group.Id == "agent");
        Assert.Equal(75, agent.ToolIds.Count); // agent 组 78 减去升 mcp 的 3 个 todo 工具
        Assert.DoesNotContain("todo_write", agent.ToolIds);
        Assert.Equal(ToolExposure.Mcp, effective.ExposureOf("todo_write"));
    }

    [Fact]
    public void Resolve_OverridePluginGroup_Throws() {
        var ex = Assert.Throws<InvalidOperationException>(() => ResolveInline(overrides: "{github: mcp}"));
        Assert.Contains("github", ex.Message);
    }

    [Fact]
    public void Resolve_UnknownOverrideKey_Throws() {
        var ex = Assert.Throws<InvalidOperationException>(() => ResolveInline(overrides: "{no_such_tool: mcp}"));
        Assert.Contains("no_such_tool", ex.Message);
    }

    [Fact]
    public void Resolve_KillSwitchOff_IgnoresOverridesAndCliGroups() {
        var manifest = ToolExposureManifest.Parse(Yaml(overrides: "{round_gate: mcp}", cliGroups: "[agent, git]"), "<inline>");

        var off = EffectiveTools.Resolve(manifest, "base", overrideEnabled: false);

        Assert.Equal(["read", "write", "edit", "bash"], off.Mcp.Select(tool => tool.Id).ToArray());
        Assert.Equal(13, off.CliGroups.Count);
        Assert.Equal(664, off.CliGroups.Sum(group => group.ToolIds.Count));

        var on = EffectiveTools.Resolve(manifest, "base", overrideEnabled: true);
        Assert.Equal(5, on.Mcp.Count);
        Assert.Equal(["agent", "git"], on.CliGroups.Select(group => group.Id).ToArray());
    }

    [Fact]
    public void Resolve_CliGroupsFollowFirstPrompt() {
        var effective = ResolveInline(cliGroups: "[agent, git]");

        Assert.Equal(["agent", "git"], effective.CliGroups.Select(group => group.Id).ToArray());
    }

    [Fact]
    public void Resolve_EnabledGroups_IntersectsCliGroups() {
        var manifest = ToolExposureManifest.Parse(Yaml(), "<inline>");

        var effective = EffectiveTools.Resolve(manifest, "base", enabledGroups: ["git", "web"], overrideEnabled: true);

        Assert.Equal(["git", "web"], effective.CliGroups.Select(group => group.Id).ToArray());
    }

    [Fact]
    public void Resolve_UnknownProfile_Throws() {
        var ex = Assert.Throws<InvalidOperationException>(() => EffectiveTools.Resolve("no-such-bot"));
        Assert.Contains("no-such-bot", ex.Message);
    }

    [Fact]
    public void InvocationHint_MatchesExposure() {
        var cli = EffectiveTools.Resolve("base");
        Assert.Contains("jcc tool call agent round_gate", cli.InvocationHint("round_gate"));

        var mcp = ResolveInline(overrides: "{round_gate: mcp}");
        var hint = mcp.InvocationHint("round_gate");
        Assert.Contains("round_gate", hint);
        Assert.DoesNotContain("jcc tool call", hint);
    }

    [Fact]
    public void Resolve_McpServeFollowsManifest() {
        Assert.Equal(McpServeExposure.All, EffectiveTools.Resolve("base").McpServe);

        var model = ResolveInline(mcpServe: "model");
        Assert.Equal(McpServeExposure.Model, model.McpServe);
    }
}