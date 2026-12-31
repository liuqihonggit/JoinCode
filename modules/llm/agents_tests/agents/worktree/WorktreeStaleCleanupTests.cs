namespace JoinCode.Agents.Tests.Worktree;

/// <summary>
/// 残留 worktree 自动清扫（TASK346）— 启动清扫只清「当前工作区通道、干净、相对工作区 HEAD 无独有提交、超出宽限期」的临时 worktree，
/// 并删除对应分支；关闭开关恢复旧的手工清理口径（30 天 + 未推送检查）。
/// </summary>
[Collection("WorktreeReclaimFlags")]
public sealed class WorktreeStaleCleanupTests {
    private const string Workspace = "/test";
    private const string GraceEnv = "JCC_PARAM_AGENT_WORKTREE_SERVICE_AUTO_RECLAIM_GRACE_MS";
    private const string AutoEnv = "JCC_WORKTREE_AUTO_RECLAIM";
    private const string StartupEnv = "JCC_WORKTREE_RECLAIM_ON_STARTUP";

    private readonly InMemoryFileOperationService _ops = new();
    private readonly RecordingGitRunner _git = new();

    public WorktreeStaleCleanupTests() {
        _ops.FileSystem.CreateDirectory(Path.Combine(Workspace, ".git"));
        _ops.FileSystem.CreateDirectory(WorktreesDir(Workspace));
    }

    [Fact]
    public async Task AutoMode_RemovesStaleCleanWorktree_AndDeletesBranch() {
        var entry = SeedWorktree("agent-deadbeef", DateTime.UtcNow.AddHours(-1));
        using var _ = WithFlags();

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(1);
        var expectedRemove = $"worktree remove --force \"{entry.Replace('\\', '/')}\"";
        var expectedWorkspace = DirectoryPath.From(Workspace).Value;
        _git.Calls.Should().Contain(c => c.Args.Replace('\\', '/') == expectedRemove && c.WorkDir.HasValue && c.WorkDir.Value.Value == expectedWorkspace,
            "必须删除超出宽限期的干净临时 worktree");
        _git.Calls.Should().Contain(c => c.Args == "branch -D worktree-agent-deadbeef" && c.WorkDir.HasValue && c.WorkDir.Value.Value == expectedWorkspace,
            "worktree 删除后要顺手清掉 worktree-agent-* 分支");
        _git.Calls.Should().Contain(c => c.Args == "worktree prune" && c.WorkDir.HasValue && c.WorkDir.Value.Value == expectedWorkspace);
    }

    [Fact]
    public async Task AutoMode_SkipsWorktreeWithinGracePeriod() {
        SeedWorktree("agent-recent01", DateTime.UtcNow);
        using var _ = WithFlags();

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(0, "宽限期内的 worktree 可能是运行中的子代理");
        _git.Calls.Should().NotContain(c => c.Args.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AutoMode_SkipsWorktreeWithUncommittedChanges() {
        SeedWorktree("agent-dirty001", DateTime.UtcNow.AddHours(-1));
        _git.StatusOutput = " M src/a.cs\n";
        using var _ = WithFlags();

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(0, "有未提交更改的 worktree 必须保留");
        _git.Calls.Should().NotContain(c => c.Args.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AutoMode_SkipsWorktreeWithOwnCommits() {
        SeedWorktree("agent-commit01", DateTime.UtcNow.AddHours(-1));
        _git.OwnCommitCount = "1";
        using var _ = WithFlags();

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(0, "子代理有独有提交时必须保留");
        _git.Calls.Should().Contain(c => c.Args == "rev-list --count HEAD --not base1234");
        _git.Calls.Should().NotContain(c => c.Args.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AutoMode_SkipsNonEphemeralDirectory() {
        SeedWorktree("my-feature", DateTime.UtcNow.AddHours(-1));
        using var _ = WithFlags();

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(0, "非临时命名的工作树属于用户资产");
    }

    [Fact]
    public async Task AutoMode_WhenBaselineHeadUnavailable_DoesNotDeleteAnything() {
        SeedWorktree("agent-nohead01", DateTime.UtcNow.AddHours(-1));
        _git.HeadFails = true;
        using var _ = WithFlags();

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(0, "拿不到工作区 HEAD 时无法判定独有提交，fail-safe 放弃清扫");
        _git.Calls.Should().NotContain(c => c.Args.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StartupFlagOff_FallsBackToLegacyThreshold_AndKeepsWorktree() {
        SeedWorktree("agent-legacy01", DateTime.UtcNow.AddHours(-1));
        using var _ = WithFlags(startup: "false");

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(0, "关闭启动清扫后回到 30 天阈值，1 小时前的目录不清");
        _git.Calls.Should().NotContain(c => c.Args.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ParentFlagOff_DisablesStartupSweep() {
        SeedWorktree("agent-parent00", DateTime.UtcNow.AddHours(-1));
        using var _ = WithFlags(parent: "false");

        await using var service = CreateService();
        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(0, "总开关关闭时子开关不生效");
    }

    [Fact]
    public async Task AutoMode_UsesLinkedWorktreeAsWorkspaceRoot() {
        // 当前目录是 linked worktree（.git 为文件）时，worktrees 目录属于当前工作区而非主仓库
        const string linked = "/linkedwt";
        using var ops = new InMemoryFileOperationService(new Testing.Common.Services.InMemoryFileSystem(), currentDirectory: linked);
        ops.FileSystem.WriteAllText(Path.Combine(linked, ".git"), "gitdir: /main/.git/worktrees/linkedwt");
        var entry = Path.Combine(WorktreesDir(linked), "agent-linked01");
        ops.FileSystem.CreateDirectory(entry);
        ops.SetDirectoryLastWriteTimeUtc(entry, DateTime.UtcNow.AddHours(-1));
        using var _ = WithFlags();
        await using var service = new AgentWorktreeService(ops, _git, ops.FileSystem);

        var cleaned = await service.CleanupStaleWorktreesAsync();

        cleaned.Should().Be(1);
        var removed = _git.Calls.Where(c => c.Args.StartsWith("worktree remove", StringComparison.Ordinal)).ToList();
        removed.Should().ContainSingle();
        removed[0].WorkDir?.Value.Should().Be(DirectoryPath.From(linked).Value, "清扫必须在工作区根执行，不能解析到主仓库");
        removed[0].Args.Should().Contain("agent-linked01");
    }

    private static string WorktreesDir(string workspace) => Path.Combine(workspace, ".jcc", "worktrees");

    private string SeedWorktree(string name, DateTime lastWriteUtc, string workspace = Workspace) {
        var path = Path.Combine(WorktreesDir(workspace), name);
        _ops.FileSystem.CreateDirectory(path);
        _ops.SetDirectoryLastWriteTimeUtc(path, lastWriteUtc);
        return path;
    }

    private AgentWorktreeService CreateService() => new(_ops, _git, _ops.FileSystem);

    private static FlagScope WithFlags(string? parent = "true", string? startup = "true") => new(parent, startup);

    private sealed class FlagScope : IDisposable {
        private readonly string? _auto;
        private readonly string? _startup;
        private readonly string? _grace;
        private int _disposed;

        public FlagScope(string? auto, string? startup) {
            _auto = Environment.GetEnvironmentVariable(AutoEnv);
            _startup = Environment.GetEnvironmentVariable(StartupEnv);
            _grace = Environment.GetEnvironmentVariable(GraceEnv);
            Environment.SetEnvironmentVariable(AutoEnv, auto);
            Environment.SetEnvironmentVariable(StartupEnv, startup);
            Environment.SetEnvironmentVariable(GraceEnv, "10000");
        }

        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
            Environment.SetEnvironmentVariable(AutoEnv, _auto);
            Environment.SetEnvironmentVariable(StartupEnv, _startup);
            Environment.SetEnvironmentVariable(GraceEnv, _grace);
        }
    }

    private sealed class RecordingGitRunner : IGitCommandRunner {
        public List<(string Args, DirectoryPath? WorkDir)> Calls { get; } = [];
        public string HeadSha { get; set; } = "base1234";
        public string OwnCommitCount { get; set; } = "0";
        public string StatusOutput { get; set; } = string.Empty;
        public string UnpushedCount { get; set; } = "3";
        public bool HeadFails { get; set; }

        public Task<GitCommandResult> ExecuteAsync(string arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) {
            Calls.Add((arguments, workingDirectory));
            if (arguments == "rev-parse HEAD") {
                return Task.FromResult(HeadFails
                    ? new GitCommandResult { Success = false, ExitCode = 128 }
                    : Ok(HeadSha + "\n"));
            }
            if (arguments.StartsWith("rev-list --count HEAD --not --remotes", StringComparison.Ordinal)) return Task.FromResult(Ok(UnpushedCount + "\n"));
            if (arguments.StartsWith("rev-list --count HEAD --not ", StringComparison.Ordinal)) return Task.FromResult(Ok(OwnCommitCount + "\n"));
            if (arguments.Contains("status --porcelain", StringComparison.Ordinal)) return Task.FromResult(Ok(StatusOutput));
            return Task.FromResult(Ok(string.Empty));
        }

        public Task<GitCommandResult> ExecuteArgvAsync(IReadOnlyList<string> arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) =>
            ExecuteAsync(string.Join(' ', arguments), workingDirectory, ct);

        public Task<MergeConflictResult> DetectMergeConflictAsync(string branch1, string branch2, DirectoryPath? workingDirectory = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(DirectoryPath? workingDirectory = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        private static GitCommandResult Ok(string output) => new() { Success = true, Output = output, ExitCode = 0 };
    }
}
