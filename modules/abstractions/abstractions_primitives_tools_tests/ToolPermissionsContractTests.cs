namespace CliNodes.Tests;

/// <summary>
/// DSG068 权限三档数据契约 —— tool_permissions.yaml 是唯一真相源：
/// 全覆盖 492 个二级 id、三档两两不交、ctl 必须等于锁定的 52 个控制面工具。
/// </summary>
public sealed class ToolPermissionsContractTests {
    private static readonly string[] ExpectedCtl = [
        "enter_plan_mode", "exit_plan_mode", "subagent_control", "plan_agent", "explore_agent",
        "verification_agent", "general_agent", "guide_agent", "team_create", "team_delete",
        "team_add_member", "team_remove_member", "team_send_message", "team_send_direct_message",
        "team_broadcast", "team_set_speaking_mode", "team_advance_round", "team_speech_choice",
        "team_mark_offline", "team_top_up", "team_rejoin_member", "team_set_member_model",
        "meeting_apply", "team_run_turn", "worktree_create", "worktree_remove", "worktree_cleanup",
        "worktree_merge", "cron_create", "cron_delete", "goal_update",
        "round_gate", "task_stop", "task_stop_batch", "agent", "agent_send_message",
        "forward_user_input", "agent_stop", "resume_timed_out_task", "continue_long_running_task",
        "stop_long_running_task", "permission_add_rule", "permission_remove_rule",
        "permission_clear_rules", "remote_trigger",
        "swarm_spawn", "swarm_batch", "swarm_list", "swarm_status", "swarm_wait", "swarm_control", "swarm_delete"
    ];

    [Fact]
    public void Secondary_CoversEveryNonPluginCliTool_ExactlyOnce() {
        var manifest = ToolPermissionsManifest.LoadDefault();
        var expected = CliGroupIndex.LoadDefault().Groups
            .Where(group => !string.Equals(group.Id, "github", StringComparison.Ordinal))
            .SelectMany(group => group.ToolIds)
            .ToHashSet(StringComparer.Ordinal);
        var actual = manifest.Allow.Concat(manifest.Ask).Concat(manifest.Ctl).ToList();
        var actualSet = actual.ToHashSet(StringComparer.Ordinal);

        Assert.Equal(492, manifest.Count);
        Assert.Equal(expected.Count, actualSet.Count);
        Assert.True(expected.SetEquals(actualSet), "权限清单与二级工具清单不一致（漏登或多余）");
        Assert.Equal(actualSet.Count, actual.Count);
    }

    [Fact]
    public void Bands_ArePairwiseDisjoint_AndCountsLocked() {
        // 分布锁死：allow 193 / ask 247 / ctl 52；任一档位数量变化都必须改文档与测试。
        var manifest = ToolPermissionsManifest.LoadDefault();
        var allow = manifest.Allow.ToHashSet(StringComparer.Ordinal);
        var ask = manifest.Ask.ToHashSet(StringComparer.Ordinal);
        var ctl = manifest.Ctl.ToHashSet(StringComparer.Ordinal);

        Assert.Equal(193, manifest.Allow.Count);
        Assert.Equal(247, manifest.Ask.Count);
        Assert.Equal(52, manifest.Ctl.Count);
        Assert.Empty(allow.Intersect(ask));
        Assert.Empty(allow.Intersect(ctl));
        Assert.Empty(ask.Intersect(ctl));
    }

    [Fact]
    public void Ctl_MatchesLockedControlPlaneSnapshot() {
        var manifest = ToolPermissionsManifest.LoadDefault();

        Assert.True(manifest.Ctl.ToHashSet(StringComparer.Ordinal)
            .SetEquals(ExpectedCtl), "ctl 清单发生漂移：控制面工具必须与 DSG068 附录 A.2.4 完全一致");
        Assert.All(ExpectedCtl, id => Assert.True(manifest.IsCtl(id)));
    }

    [Fact]
    public void MergeSubAgentDenied_AppendsAllCtlWithoutDuplicates() {
        var manifest = ToolPermissionsManifest.LoadDefault();

        var merged = manifest.MergeSubAgentDenied(["Bash", "team_create", "Read"]);

        Assert.Equal(3 + 51, merged.Count); // 已有项保留，team_create 不重复
        Assert.Equal(["Bash", "team_create", "Read"], merged.Take(3).ToArray());
        Assert.All(manifest.Ctl, id => Assert.Contains(id, merged));
        Assert.Equal(merged.Count, merged.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Parse_RejectsDuplicateIdAndUnknownBand() {
        var duplicate = """
            version: 1
            secondary:
              allow: [read]
              ask: [read]
              ctl: []
            """;
        Assert.Throws<InvalidOperationException>(() => ToolPermissionsManifest.Parse(duplicate, "<test>"));

        var unknown = """
            version: 1
            secondary:
              allow: []
              ask: []
              ctl: []
              extra: []
            """;
        Assert.Throws<InvalidOperationException>(() => ToolPermissionsManifest.Parse(unknown, "<test>"));
    }

    [Fact]
    public async Task PolicyFiles_ToolLevelAskMatchesAskBandExactly() {
        await using var fs = new PhysicalFileSystem();
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir) && !fs.FileExists(Path.Combine(dir, "resources", "tools", "tool_permissions.yaml")))
            dir = Path.GetDirectoryName(dir) ?? "";
        Assert.False(string.IsNullOrEmpty(dir), "找不到仓库根目录（resources/tools/tool_permissions.yaml）");

        var ask = ToolPermissionsManifest.LoadDefault().Ask.ToHashSet(StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in fs.GetFiles(Path.Combine(dir, "resources", "tools", "policies"), "*.yaml", SearchOption.TopDirectoryOnly)) {
            var text = await fs.ReadAllText(file);
            var inTools = false;
            string? current = null;
            foreach (var rawLine in text.Split('\n')) {
                var line = rawLine.TrimEnd('\r');
                if (line == "tools:") {
                    inTools = true;
                    continue;
                }
                if (!inTools) continue;
                var toolMatch = System.Text.RegularExpressions.Regex.Match(line, @"^  ([^\s#][^:]*):\s*$");
                if (toolMatch.Success) {
                    current = toolMatch.Groups[1].Value.Trim().Trim('"');
                    continue;
                }
                var effectMatch = System.Text.RegularExpressions.Regex.Match(line, @"^    effect:\s*(\S+)\s*$");
                if (!effectMatch.Success || current is null) continue;
                // slash 策略键保留原生命令语法 /add-dir；契约对账按 DSG069 canonical snake_case 归一。
                var id = current.TrimStart('/').Replace('-', '_');
                var expected = ask.Contains(id) ? "ask" : "allow";
                Assert.Equal(expected, effectMatch.Groups[1].Value);
                if (expected == "ask") found.Add(id);
                current = null;
            }
        }
        Assert.Equal(247, found.Count);
        Assert.True(ask.SetEquals(found), "policies/*.yaml 的 effect: ask 集合与 tool_permissions.yaml 的 ask 档不一致");
    }
}