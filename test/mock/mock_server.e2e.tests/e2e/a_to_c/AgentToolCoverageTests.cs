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