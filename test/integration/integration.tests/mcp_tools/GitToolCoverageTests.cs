namespace Integration.Tests.McpTools;

/// <summary>
/// git_/worktree 工具巡检覆盖（TASK072 E 项）— ADR 0267 后 git_* 属 git 组（jcc-tool-git）、
/// worktree_* 属 agent 组（jcc-tool-agent）的 process 放置工具，不再注册进宿主注册表；
/// 宿主 exec 必须按放置规则拒绝并给出分组 exe 指引（回归锁 #1201）。
/// </summary>
public sealed class GitToolCoverageTests {
    /// <summary>文档要求覆盖的 14 个 git_/worktree 工具（与工具名常量对齐）。</summary>
    public static readonly string[] GitTools = [
        "git_status", "git_add", "git_commit", "git_log", "git_diff", "git_branch",
        "git_push", "git_pull", "git_clone", "git_reset", "git_clean",
        "worktree_create", "worktree_remove", "worktree_merge",
    ];

    [Fact]
    public async Task AllGitTools_ExecuteThroughHandler_WithStubRunner() {
        await using var host = new IsolatedTestHost(
            withTestPipelines: true, disposeProvider: false);
        await host.InitializeMcpAsync().ConfigureAwait(true);
        var gateway = host.GetRequiredService<IToolExecutionGateway>();
        // exec 未登记为自动放行，隔离宿主默认会弹确认 — 切 Bypass 让放置拒绝链路可直达
        await host.GetRequiredService<IToolPermissionManager>().SetPermissionModeAsync(PermissionMode.Bypass).ConfigureAwait(true);
        var allTools = await host.GetRequiredService<IMcpToolRegistry>().GetAllToolInfosAsync().ConfigureAwait(true);
        var registered = allTools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

        var failures = new List<string>();
        foreach (var toolName in GitTools) {
            if (registered.Contains(toolName)) {
                failures.Add($"{toolName}: 属 process 放置，不应再注册进宿主注册表");
                continue;
            }
            var args = new Dictionary<string, JsonElement> {
                ["tool"] = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(toolName)).RootElement.Clone(),
                ["args"] = JsonDocument.Parse("\"{}\"").RootElement.Clone(),
            };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var result = await gateway.ExecuteAsync(ToolName.Parse("exec"), args, cts.Token).ConfigureAwait(true);
            var text = result.Content.FirstOrDefault()?.Text ?? "";
            if (!result.IsError) {
                failures.Add($"{toolName}: exec 应拒绝 process 工具，实际未报错: {text}");
                continue;
            }
            if (toolName is "git_reset" or "git_clean") {
                // 这两个历史名不在 tool_exposure.yaml 清单中：按未找到工具拒绝
                if (!text.Contains("未找到工具", StringComparison.Ordinal))
                    failures.Add($"{toolName}: 预期未找到工具提示，实际: {text}");
                continue;
            }
            var expectedExe = toolName.StartsWith("git_", StringComparison.Ordinal) ? "jcc-tool-git" : "jcc-tool-agent";
            if (!text.Contains("placement=process", StringComparison.Ordinal) || !text.Contains(expectedExe, StringComparison.Ordinal))
                failures.Add($"{toolName}: 预期 placement=process 并指引 {expectedExe}，实际: {text}");
        }

        failures.Should().BeEmpty("git_/worktree 工具应全部迁出宿主注册表，且被 exec 按放置规则拒绝并指引分组 exe");
    }

    [Fact]
    public void GitToolNames_AreCoveredByStrategyAsExecutable() {
        var strategy = new DefaultToolValidationStrategy();
        foreach (var name in GitTools) {
            var tool = new ToolInfo { Name = name, Category = "git" };
            var kind = strategy.GetKind(tool);
            kind.Should().NotBe(ToolValidationKind.Skip, $"{name} 不应再被策略跳过");
        }
    }
}
