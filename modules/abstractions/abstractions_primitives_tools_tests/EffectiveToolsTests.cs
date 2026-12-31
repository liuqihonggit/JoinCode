namespace CliNodes.Tests;

/// <summary>DSG068 运行时语义 — EffectiveTools 是四个消费方唯一的暴露计算入口。</summary>
public sealed class EffectiveToolsTests {
    private static readonly JoinCode.Abstractions.Interfaces.IFileSystem s_fs = new PhysicalFileSystem();
    private static string Yaml(string overrides = "{}", string cliGroups = "all", string mcpServe = "all") {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir) && !s_fs.FileExists(Path.Combine(dir, "resources", "tools", "tool_exposure.yaml")))
            dir = Path.GetDirectoryName(dir) ?? "";
        var path = Path.Combine(dir, "resources", "tools", "tool_exposure.yaml");
        var text = s_fs.ReadAllText(path).AsTask().GetAwaiter().GetResult().ReplaceLineEndings("\n");
        text = ReplaceFirst(text, "      cli_groups: all", $"      cli_groups: {cliGroups}");
        text = ReplaceFirst(text, "    overrides: {}", $"    overrides: {overrides}");
        text = ReplaceFirst(text, "  exposure: all", $"  exposure: {mcpServe}");
        return text;
    }

    private static string ReplaceFirst(string text, string oldValue, string newValue) {
        var index = text.IndexOf(oldValue, StringComparison.Ordinal);
        if (index < 0) throw new InvalidOperationException("YAML 缺少片段: " + oldValue);
        return text[..index] + newValue + text[(index + oldValue.Length)..];
    }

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

        Assert.Equal(["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools"], effective.Mcp.Select(tool => tool.Id).ToArray());
        Assert.All(effective.Mcp, tool => Assert.Equal(ToolTier.Primary, tool.Tier));
        Assert.All(effective.Mcp, tool => Assert.Equal(ToolExposure.Mcp, tool.Exposure));
    }

    [Fact]
    public void Resolve_DefaultBase_NoMcpToolInCliGroups() {
        var effective = EffectiveTools.Resolve("base");
        var mcpIds = effective.Mcp.Select(tool => tool.Id).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(13, effective.CliGroups.Count);
        Assert.Equal(667, effective.CliGroups.Sum(group => group.ToolIds.Count)); // 671 - 4 个报错门控工具（无错误信号时隐藏）
        Assert.Equal(387, effective.CliGroups.Sum(group => group.IsolatedCount));
        Assert.DoesNotContain(effective.CliGroups.SelectMany(group => group.ToolIds), mcpIds.Contains);
    }

    [Fact]
    public void Resolve_DefaultBase_StaticSurfaceHidesGatedErrorTools() {
        var effective = EffectiveTools.Resolve("base");
        var system = Assert.Single(effective.CliGroups, group => group.Id == "system");

        Assert.Equal(75, system.ToolIds.Count); // 79 - 4 个报错门控工具：静态面只放 always 工具
        Assert.DoesNotContain("diagnose_error", system.ToolIds);
        Assert.DoesNotContain("fix_shell_error", system.ToolIds);
        Assert.DoesNotContain("fix_file_error", system.ToolIds);
        Assert.DoesNotContain("fix_merge_conflict", system.ToolIds);
    }

    [Fact]
    public void Resolve_ErrorSignal_DoesNotMutateStaticSurface() {
        var signal = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(10));

        var effective = EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(), "base",
            options: new ToolExposureResolveOptions { Signal = signal });

        // 门控工具绝不进 tools 字段/CLI 目录（条件暴露走聊天记录追加公告，前缀保持稳定）
        Assert.Equal(["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools"], effective.Mcp.Select(tool => tool.Id).ToArray());
        var system = Assert.Single(effective.CliGroups, group => group.Id == "system");
        Assert.Equal(75, system.ToolIds.Count);
        Assert.Equal(667, effective.CliGroups.Sum(group => group.ToolIds.Count));
    }

    [Fact]
    public void Resolve_GateTotalSwitchOff_FallsBackToLegacyStaticExposure() {
        var effective = EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(), "base", options: new ToolExposureResolveOptions {
            Signal = Signal(errorActive: true, lastErrorAt: s_t0), GateEnabled = false });

        Assert.Equal(["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools"], effective.Mcp.Select(tool => tool.Id).ToArray());
        Assert.Equal(671, effective.CliGroups.Sum(group => group.ToolIds.Count)); // 遗留静态暴露：含 4 个报错工具
        var system = Assert.Single(effective.CliGroups, group => group.Id == "system");
        Assert.Contains("diagnose_error", system.ToolIds);
    }

    [Fact]
    public void Resolve_DynamicTools_NeverEnterMcpField() {
        var manifest = ToolExposureManifest.LoadDefault();
        var cases = new[] {
            new ToolExposureResolveOptions { Signal = Signal() },
            new ToolExposureResolveOptions { Signal = Signal(aiSlashEnabled: true) },
            new ToolExposureResolveOptions { Signal = Signal(pointerInjected: true, pointerInjectedAt: s_t0) },
            new ToolExposureResolveOptions { Signal = Signal(aiSlashEnabled: true, pointerInjected: true, pointerInjectedAt: s_t0) },
            new ToolExposureResolveOptions { Signal = Signal(aiSlashEnabled: true, pointerInjected: true), GateEnabled = false }
        };

        foreach (var options in cases) {
            var effective = EffectiveTools.Resolve(manifest, "base", options: options);
            Assert.Equal(["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools"], effective.Mcp.Select(tool => tool.Id).ToArray());
            Assert.DoesNotContain("slash_call", effective.Mcp.Select(tool => tool.Id));
            Assert.DoesNotContain("recall_map", effective.Mcp.Select(tool => tool.Id));
        }
    }

    [Fact]
    public void Announcer_Poll_DynamicTools_OnlyViaHistoryAnnouncement() {
        var manifest = ToolExposureManifest.LoadDefault();
        var slash = ToolExposureAnnouncer.Poll(manifest, Signal(aiSlashEnabled: true),
            gateEnabled: true, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600);
        var recall = ToolExposureAnnouncer.Poll(manifest, Signal(pointerInjected: true, pointerInjectedAt: s_t0),
            gateEnabled: true, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600);
        var off = ToolExposureAnnouncer.Poll(manifest, Signal(),
            gateEnabled: true, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600);

        var slashItem = Assert.Single(slash);
        Assert.Equal("slash_call", slashItem.ToolId);
        Assert.Equal(string.Empty, slashItem.GroupId);
        Assert.Contains("--command string 必填", slashItem.Params, StringComparison.Ordinal);
        var recallItem = Assert.Single(recall);
        Assert.Equal("recall_map", recallItem.ToolId);
        Assert.Contains("--map_id string 可选", recallItem.Params, StringComparison.Ordinal);
        Assert.Empty(off);

        var rendered = ToolExposureAnnouncer.Render(slash);
        Assert.Contains("exec --tool slash_call --args '{...}'", rendered, StringComparison.Ordinal);
        Assert.Contains("  参数: --command string 必填", rendered, StringComparison.Ordinal);
        Assert.Contains("AI 斜杠入口开启", rendered, StringComparison.Ordinal);
        Assert.Empty(ToolExposureAnnouncer.Poll(manifest, Signal(aiSlashEnabled: true),
            gateEnabled: false, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600));
    }

    [Fact]
    public void Announcer_Poll_OnErrorWithinWindow_AnnouncesFourErrorTools() {
        var signal = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(10));

        var open = ToolExposureAnnouncer.Poll(ToolExposureManifest.LoadDefault(), signal,
            gateEnabled: true, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600);

        Assert.Equal(["diagnose_error", "fix_shell_error", "fix_file_error", "fix_merge_conflict"],
            open.Select(item => item.ToolId).ToArray());
        var diagnose = open[0];
        Assert.Equal("system", diagnose.GroupId);
        Assert.False(string.IsNullOrWhiteSpace(diagnose.Summary));
        Assert.Contains("--errorMessage string 必填", diagnose.Params, StringComparison.Ordinal);
        Assert.Contains("--failedToolName string 必填", diagnose.Params, StringComparison.Ordinal);
        Assert.True(diagnose.WindowActive);
        Assert.Equal(s_t0.AddSeconds(600), diagnose.ExpiresAt);
        Assert.Equal(s_t0, diagnose.Anchor);
    }

    [Fact]
    public void Announcer_Poll_WindowExpiryAndSubSwitches() {
        var manifest = ToolExposureManifest.LoadDefault();
        var expired = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(601));
        var noError = Signal(now: s_t0.AddSeconds(1));

        Assert.Empty(ToolExposureAnnouncer.Poll(manifest, expired));

        // 时间窗口子开关关闭：忽略到期，且不再计价有效期
        var noWindow = ToolExposureAnnouncer.Poll(manifest, expired,
            gateEnabled: true, gateOnError: true, gateTimeWindow: false);
        Assert.Equal(4, noWindow.Count);
        Assert.All(noWindow, item => {
            Assert.False(item.WindowActive);
            Assert.Null(item.ExpiresAt);
        });

        // 报错子开关关闭 / 总开关关闭 / 无错误信号：一律不公告
        Assert.Empty(ToolExposureAnnouncer.Poll(manifest, expired,
            gateEnabled: true, gateOnError: false, gateTimeWindow: true));
        Assert.Empty(ToolExposureAnnouncer.Poll(manifest, expired,
            gateEnabled: false, gateOnError: true, gateTimeWindow: true));
        Assert.Empty(ToolExposureAnnouncer.Poll(manifest, noError));
    }

    [Fact]
    public void Announcer_Render_ContainsCliCommandValidityAndMarker() {
        var signal = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(10));
        var open = ToolExposureAnnouncer.Poll(ToolExposureManifest.LoadDefault(), signal,
            gateEnabled: true, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600);

        var text = ToolExposureAnnouncer.Render(open);

        Assert.StartsWith(ToolExposureAnnouncer.OpenTag, text, StringComparison.Ordinal);
        Assert.EndsWith(ToolExposureAnnouncer.CloseTag, text, StringComparison.Ordinal);
        Assert.Contains("exec --tool diagnose_error --args '{...}'", text, StringComparison.Ordinal);
        Assert.Contains("  参数: --errorMessage string 必填 失败的错误信息", text, StringComparison.Ordinal);
        Assert.Contains("--workingDirectory string 可选 工作目录路径", text, StringComparison.Ordinal);
        Assert.Contains("有效期至 2026-12-30T12:10:00Z", text, StringComparison.Ordinal);
        Assert.All(open, item => Assert.Contains(ToolExposureAnnouncer.MarkerToken(item), text, StringComparison.Ordinal));

        var noWindow = ToolExposureAnnouncer.Poll(ToolExposureManifest.LoadDefault(), signal,
            gateEnabled: true, gateOnError: true, gateTimeWindow: false);
        Assert.Contains("不设有效期", ToolExposureAnnouncer.Render(noWindow), StringComparison.Ordinal);
    }

    [Fact]
    public void Announcer_MarkerToken_DiffersPerAnchor() {
        var first = ToolExposureAnnouncer.MarkerToken("diagnose_error", s_t0);
        var second = ToolExposureAnnouncer.MarkerToken("diagnose_error", s_t0.AddSeconds(1));

        Assert.NotEqual(first, second);
        Assert.Contains("diagnose_error", first, StringComparison.Ordinal);
    }

    [Fact]
    public void EvaluateGate_ComposableFlags_AreAndSemantics() {
        var spec = new ToolExposureSpec("x", ToolExposure.Mcp, ToolExposureGate.OnError | ToolExposureGate.WithinTimeWindow, WindowSeconds: 5);
        var open = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(5));
        var expired = Signal(errorActive: true, lastErrorAt: s_t0, now: s_t0.AddSeconds(6));
        var noError = Signal(errorActive: false, now: s_t0.AddSeconds(1));

        Assert.True(ToolExposureGateEvaluator.Evaluate(spec, open, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600));
        Assert.False(ToolExposureGateEvaluator.Evaluate(spec, expired, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600));
        Assert.False(ToolExposureGateEvaluator.Evaluate(spec, noError, gateOnError: true, gateTimeWindow: true, defaultWindowSeconds: 600));
        Assert.True(ToolExposureGateEvaluator.Evaluate(spec, expired, gateOnError: true, gateTimeWindow: false, defaultWindowSeconds: 600));
    }

    [Fact]
    public void EvaluateGate_WithinTimeWindowAlone_AnchorsAtEpoch() {
        var spec = new ToolExposureSpec("x", ToolExposure.Mcp, ToolExposureGate.WithinTimeWindow);

        Assert.True(ToolExposureGateEvaluator.Evaluate(spec, Signal(now: s_t0.AddSeconds(60)), true, true, 60));
        Assert.False(ToolExposureGateEvaluator.Evaluate(spec, Signal(now: s_t0.AddSeconds(61)), true, true, 60));
    }

    [Fact]
    public void EvaluateGate_PointerAndWindow_AnchorIsPointerInjectedAt() {
        var spec = new ToolExposureSpec("x", ToolExposure.Mcp,
            ToolExposureGate.OnContextMapPointer | ToolExposureGate.WithinTimeWindow, WindowSeconds: 30);

        Assert.True(ToolExposureGateEvaluator.Evaluate(spec,
            Signal(pointerInjected: true, pointerInjectedAt: s_t0, now: s_t0.AddSeconds(30)), true, true, 600));
        Assert.False(ToolExposureGateEvaluator.Evaluate(spec,
            Signal(pointerInjected: true, pointerInjectedAt: s_t0, now: s_t0.AddSeconds(31)), true, true, 600));
        Assert.False(ToolExposureGateEvaluator.Evaluate(spec,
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

        Assert.Equal(["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools", "round_gate"],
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
        Assert.Equal(61, effective.Mcp.Count); // 9 个一级 + 52 个 agent host 成员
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

        Assert.Equal(["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools", "todo_write", "todo_list", "todo_update"],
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

        Assert.Equal(["read", "write", "edit", "bash", "exec", "todo", "compact_context", "swarm", "find_tools"], off.Mcp.Select(tool => tool.Id).ToArray());
        Assert.Equal(13, off.CliGroups.Count);
        Assert.Equal(667, off.CliGroups.Sum(group => group.ToolIds.Count)); // 开关只忽略 overrides/cli_groups；门控仍按默认开关隐藏 4 个报错工具

        var on = EffectiveTools.Resolve(manifest, "base", overrideEnabled: true);
        Assert.Equal(10, on.Mcp.Count);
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
        Assert.Contains("exec --tool round_gate --args '{...}'", cli.InvocationHint("round_gate"));
        Assert.Contains("jcc tool call git git_status", cli.InvocationHint("git_status"));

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