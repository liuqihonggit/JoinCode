namespace CliNodes.Tests;

/// <summary>DSG068 运行时语义 — EffectiveTools 是四个消费方唯一的暴露计算入口。</summary>
public sealed class EffectiveToolsTests {
    private static string Yaml(string overrides = "{}", string cliGroups = "all", string mcpServe = "all") => $"""
        schema_version: 2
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

    private static readonly DateTimeOffset s_t0 = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static ToolExposureSignal Signal(
        bool errorActive = false,
        DateTimeOffset? lastErrorAt = null,
        bool pointerInjected = false,
        DateTimeOffset? pointerInjectedAt = null,
        bool aiSlashEnabled = false,
        DateTimeOffset? now = null) =>
        new(now ?? s_t0, s_t0, errorActive, lastErrorAt, pointerInjected, pointerInjectedAt, aiSlashEnabled);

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
        Assert.Equal(666, effective.CliGroups.Sum(group => group.ToolIds.Count)); // 670 - 4 个报错门控工具（无错误信号时隐藏）
        Assert.Equal(387, effective.CliGroups.Sum(group => group.IsolatedCount));
        Assert.DoesNotContain(effective.CliGroups.SelectMany(group => group.ToolIds), mcpIds.Contains);
    }

    [Fact]
    public void Resolve_DefaultBase_GatedErrorToolsHiddenWithoutError() {
        var effective = EffectiveTools.Resolve("base");
        var system = Assert.Single(effective.CliGroups, group => group.Id == "system");

        Assert.Equal(75, system.ToolIds.Count); // 79 - 4 个报错门控工具
        Assert.DoesNotContain("diagnose_error", system.ToolIds);
        Assert.DoesNotContain("fix_shell_error", system.ToolIds);
        Assert.DoesNotContain("fix_file_error", system.ToolIds);
        Assert.DoesNotContain("fix_merge_conflict", system.ToolIds);
    }

    [Fact]
    public void Resolve_ErrorSignal_ExposesErrorToolsWithinWindow() {
        var signal = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(10));

        var effective = EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(), "base",
            options: new ToolExposureResolveOptions { Signal = signal });

        var ids = effective.Mcp.Select(tool => tool.Id).ToArray();
        Assert.Contains("diagnose_error", ids);
        Assert.Contains("fix_shell_error", ids);
        Assert.Contains("fix_file_error", ids);
        Assert.Contains("fix_merge_conflict", ids);
        var system = Assert.Single(effective.CliGroups, group => group.Id == "system");
        Assert.DoesNotContain("diagnose_error", system.ToolIds); // 门控 mcp 不在 CLI 目录
    }

    [Fact]
    public void Resolve_ErrorSignal_ExpiresAfterDefaultWindow() {
        var manifest = ToolExposureManifest.LoadDefault();

        var boundary = EffectiveTools.Resolve(manifest, "base", options: new ToolExposureResolveOptions {
            Signal = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(600)) });
        var expired = EffectiveTools.Resolve(manifest, "base", options: new ToolExposureResolveOptions {
            Signal = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(601)) });

        Assert.Contains("diagnose_error", boundary.Mcp.Select(tool => tool.Id));
        Assert.Equal(4, expired.Mcp.Count);
        Assert.DoesNotContain("diagnose_error", expired.Mcp.Select(tool => tool.Id));
    }

    [Fact]
    public void Resolve_GateOnErrorSwitchOff_HidesErrorToolsEvenWhenErrorActive() {
        var effective = EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(), "base", options: new ToolExposureResolveOptions {
            Signal = Signal(errorActive: true, lastErrorAt: s_t0), GateOnError = false });

        Assert.Equal(4, effective.Mcp.Count);
        Assert.Equal(666, effective.CliGroups.Sum(group => group.ToolIds.Count));
    }

    [Fact]
    public void Resolve_GateTimeWindowSwitchOff_IgnoresWindowExpiry() {
        var effective = EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(), "base", options: new ToolExposureResolveOptions {
            Signal = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(601)), GateTimeWindow = false });

        Assert.Contains("diagnose_error", effective.Mcp.Select(tool => tool.Id));
    }

    [Fact]
    public void Resolve_GateTotalSwitchOff_FallsBackToLegacyStaticExposure() {
        var effective = EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(), "base", options: new ToolExposureResolveOptions {
            Signal = Signal(errorActive: true, lastErrorAt: s_t0), GateEnabled = false });

        Assert.Equal(["read", "write", "edit", "bash"], effective.Mcp.Select(tool => tool.Id).ToArray());
        Assert.Equal(670, effective.CliGroups.Sum(group => group.ToolIds.Count)); // 遗留静态暴露：含 4 个报错工具
        var system = Assert.Single(effective.CliGroups, group => group.Id == "system");
        Assert.Contains("diagnose_error", system.ToolIds);
    }

    [Fact]
    public void Resolve_DynamicTools_FollowGatesFromManifest() {
        var manifest = ToolExposureManifest.LoadDefault();

        var off = EffectiveTools.Resolve(manifest, "base", options: new ToolExposureResolveOptions { Signal = Signal() });
        var slash = EffectiveTools.Resolve(manifest, "base", options: new ToolExposureResolveOptions {
            Signal = Signal(aiSlashEnabled: true) });
        var recall = EffectiveTools.Resolve(manifest, "base", options: new ToolExposureResolveOptions {
            Signal = Signal(pointerInjected: true, pointerInjectedAt: s_t0) });

        Assert.DoesNotContain("slash_call", off.Mcp.Select(tool => tool.Id));
        Assert.DoesNotContain("recall_map", off.Mcp.Select(tool => tool.Id));
        Assert.Contains("slash_call", slash.Mcp.Select(tool => tool.Id));
        Assert.Contains("recall_map", recall.Mcp.Select(tool => tool.Id));
    }

    [Fact]
    public void EvaluateGate_ComposableFlags_AreAndSemantics() {
        var spec = new ToolExposureSpec("x", ToolExposure.Mcp, ToolExposureGate.OnError | ToolExposureGate.WithinTimeWindow, WindowSeconds: 5);
        var open = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(5));
        var expired = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(6));
        var noError = Signal(errorActive: false, now: s_t0.AddSeconds(1));

        Assert.True(EffectiveTools.EvaluateGate(spec, open, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600));
        Assert.False(EffectiveTools.EvaluateGate(spec, expired, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600));
        Assert.False(EffectiveTools.EvaluateGate(spec, noError, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600));
        Assert.True(EffectiveTools.EvaluateGate(spec, expired, gateOnError: true, gateTimeWindow: false, defaultWindowSeconds: 600));
    }

    [Fact]
    public void EvaluateGate_WithinTimeWindowAlone_AnchorsAtEpoch() {
        var spec = new ToolExposureSpec("x", ToolExposure.Mcp, ToolExposureGate.WithinTimeWindow);

        Assert.True(EffectiveTools.EvaluateGate(spec, Signal(now: s_t0.AddSeconds(60)), true, true, 60));
        Assert.False(EffectiveTools.EvaluateGate(spec, Signal(now: s_t0.AddSeconds(61)), true, true, 60));
    }

    [Fact]
    public void EvaluateGate_PointerAndWindow_AnchorIsPointerInjectedAt() {
        var spec = new ToolExposureSpec("x", ToolExposure.Mcp,
            ToolExposureGate.OnContextMapPointer | ToolExposureGate.WithinTimeWindow, WindowSeconds: 30);

        Assert.True(EffectiveTools.EvaluateGate(spec,
            Signal(pointerInjected: true, pointerInjectedAt: s_t0, now: s_t0.AddSeconds(30)), true, true, 600));
        Assert.False(EffectiveTools.EvaluateGate(spec,
            Signal(pointerInjected: true, pointerInjectedAt: s_t0, now: s_t0.AddSeconds(31)), true, true, 600));
        Assert.False(EffectiveTools.EvaluateGate(spec,
            Signal(pointerInjected: false, now: s_t0.AddSeconds(1)), true, true, 600));
    }

    [Fact]
    public void ToolExposureRuntime_RecordAndReset_DrivesCapture() {
        try {
            ToolExposureRuntime.Reset();
            Assert.False(ToolExposureRuntime.Capture().ErrorActive);

            ToolExposureRuntime.RecordToolResult("read", isError: true);
            var signal = ToolExposureRuntime.Capture();
            Assert.True(signal.ErrorActive);
            Assert.Equal("read", ToolExposureRuntime.LastErrorToolId);
            Assert.NotNull(signal.LastErrorAt);

            ToolExposureRuntime.RecordToolResult("read", isError: false);
            Assert.False(ToolExposureRuntime.Capture().ErrorActive);
        } finally {
            ToolExposureRuntime.Reset();
        }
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
        Assert.Equal(670, off.CliGroups.Sum(group => group.ToolIds.Count));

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