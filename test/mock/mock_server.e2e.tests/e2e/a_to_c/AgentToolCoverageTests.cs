namespace MockServer.E2E.Tests;

/// <summary>
/// Agent / 子代理 spawn 工具 E2E 覆盖测试 — 拆分自 CoverageExpansionTests 以启用 xUnit 集合并行
/// </summary>
[Collection("MockServerShared8")]
public sealed class AgentToolCoverageTests : CoverageTestBase {
    public AgentToolCoverageTests(ITestOutputHelper output, MockServerSharedFixture fixture) : base(output, fixture) { }

    // ============================================================
    // Agent / 子代理 spawn 测试
    // ============================================================

    [Fact]
    public async Task AgentSpawn_ToolCall_ShouldSpawnSubAgent() {
        await RunScriptAsync(MissingCoverageScripts.AgentSpawnToolCall).ConfigureAwait(true);
    }

    [Fact]
    public async Task AgentSpawnViaSpawnTool_ShouldWork() {
        await RunScriptAsync(MissingCoverageScripts.AgentSpawnViaTool).ConfigureAwait(true);
    }

    [Fact]
    public async Task AgentWorktreeIsolation_ShouldCreateWorktree() {
        var fixtureDir = await CreateGitFixtureAsync().ConfigureAwait(true);
        MissingCoverageScripts.WorktreeIsolationDirectory = fixtureDir;
        try {
            await RunScriptAsync(MissingCoverageScripts.AgentWorktreeIsolation).ConfigureAwait(true);
        } finally {
            MissingCoverageScripts.WorktreeIsolationDirectory = null;
            try {
                TestConfiguration.FileSystem.DeleteDirectory(fixtureDir, recursive: true);
            } catch (Exception ex) {
                Output.WriteLine($"[WorktreeE2E] ⚠ 临时 git 仓库清理失败（%TEMP% 残留无害）: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// AGT007 L3：真实 exe 下子代理输出超预算应落盘到 <c>.xxx/subagent/</c>，并顺手清理超期归档。
    /// <para>通过 settings.json 的 <c>current.subAgent</c> 把预算压到 1 token 并关掉 L2 自摘要 ——
    /// 默认 5 万 token 预算在 mock 输出量级下永远不会触发落盘，这条链路此前没有任何 e2e 覆盖。</para>
    /// </summary>
    [Fact]
    public async Task SubAgentOversizedOutput_ShouldArchiveAndPruneExpired() {
        var fs = TestConfiguration.FileSystem;
        var workDir = fs.CombinePath(Path.GetTempPath(), $"jcc_e2e_archive_{Guid.NewGuid():N}");
        var archiveDir = fs.CombinePath(workDir, ".xxx", "subagent");
        fs.CreateDirectory(archiveDir);
        var stale = fs.CombinePath(archiveDir, "agent-stale_20200101000000000.md");
        await fs.WriteAllTextAsync(stale, "expired archive").ConfigureAwait(true);

        try {
            var script = new ConversationScript {
                Name = "子代理输出超预算 → L3 落盘 + 过期归档清理",
                WorkingDirectory = workDir,
                SubAgentOutputTokenBudget = 1,
                Turns = [
                    new ConversationTurn {
                        UserInput = "帮我检查项目中的README文件",
                        AiResponse = new MockResponseScript {
                            Type = MockResponseType.WithToolCalls,
                            TextResponse = "",
                            ToolCalls = [
                                new MockToolCallScript {
                                    // 必须用同步等待型工具（plan_agent 会 SpawnAgent + WaitForAgent），
                                    // 走 BuildAgentOutputAsync；agent 工具是后台 teammate，不经过 L0-L3
                                    ToolName = "plan_agent",
                                    Arguments = new { goal = "检查当前目录下 README 文件" }
                                }
                            ],
                            FollowUpText = null
                        },
                        Asserts = [
                            new OutputAssert { Type = AssertType.ContainsToolCall, Expected = "plan_agent", Description = "应包含 plan_agent 工具调用" },
                            new OutputAssert { Type = AssertType.NoErrors, Expected = "", Description = "不应有错误" },
                        ]
                    }
                ],
                MockServerExtraTextResponses = [
                    "这是子代理输出的第一段完整内容，长度明显超过一个 token 的预算。",
                    "子代理任务完成，附加一段说明以保证输出超预算。"
                ]
            };

            await RunScriptAsync(script).ConfigureAwait(true);

            Assert.NotEmpty(fs.EnumerateFiles(archiveDir, "*.md", SearchOption.TopDirectoryOnly));
            Assert.False(fs.FileExists(stale), "超过 7 天保留期的归档文件应在落盘时被清理");
        } finally {
            try {
                fs.DeleteDirectory(workDir, recursive: true);
            } catch (Exception ex) {
                Output.WriteLine($"[ArchiveE2E] ⚠ 临时目录清理失败（%TEMP% 残留无害）: {ex.Message}");
            }
        }
    }

    /// <summary>创建临时 git 仓库 — worktree 隔离测试的 jcc 工作目录，避免污染主仓库分支。</summary>
    private static async Task<string> CreateGitFixtureAsync() {
        var fs = TestConfiguration.FileSystem;
        var dir = fs.CombinePath(Path.GetTempPath(), $"jcc_e2e_worktree_{Guid.NewGuid():N}");
        fs.CreateDirectory(dir);
        await fs.WriteAllTextAsync(fs.CombinePath(dir, "README.md"), "# E2E worktree fixture\n").ConfigureAwait(true);
        await RunGitAsync(dir, "init").ConfigureAwait(true);
        await RunGitAsync(dir, "config", "user.email", "e2e@example.com").ConfigureAwait(true);
        await RunGitAsync(dir, "config", "user.name", "E2E").ConfigureAwait(true);
        await RunGitAsync(dir, "add", ".").ConfigureAwait(true);
        await RunGitAsync(dir, "commit", "-m", "init").ConfigureAwait(true);
        return dir;
    }

    /// <summary>执行 git 命令，失败时抛出包含 stderr 的异常。</summary>
    private static async Task RunGitAsync(string workingDirectory, params string[] args) {
        var psi = new System.Diagnostics.ProcessStartInfo {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = System.Diagnostics.Process.Start(psi)
            ?? throw new InvalidOperationException($"无法启动 git {string.Join(' ', args)}");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(true);
        var stdout = await stdoutTask.ConfigureAwait(true);
        var stderr = await stderrTask.ConfigureAwait(true);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} 失败: {stderr}{stdout}");
    }

    // ============================================================
    // 批量工具测试 — 每批覆盖多个同类工具
    // ============================================================

    [Fact]
    public async Task AgentTools_Batch_ShouldCoverAll() {
        await RunScriptAsync(BatchAgentToolScripts.AgentToolsBatch).ConfigureAwait(true);
    }
}