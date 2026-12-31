namespace JoinCode.Agents.Tests.Worktree;

/// <summary>
/// Worktree 配置中间件 hooksPath 守卫测试 — 验证 ProjectFootprintWorktreeHooks 开关关闭时照旧写 core.hooksPath、开启时零 git 配置调用（ADR 0258）。
/// </summary>
public sealed class WorktreeConfigMiddlewareHooksPathTests {
    [Fact]
    public async Task HooksPathFlagOff_WritesSharedGitConfig() {
        var captured = await RunConfigMiddlewareAsync("0");

        captured.Should().Contain("config --get core.hooksPath");
        captured.Should().Contain(args => args.StartsWith("config core.hooksPath ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HooksPathFlagOn_SkipsGitConfigCalls() {
        var captured = await RunConfigMiddlewareAsync("1");

        captured.Should().BeEmpty();
    }

    private static async Task<List<string>> RunConfigMiddlewareAsync(string flagValue) {
        var previous = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS");
        try {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS", flagValue);
            var fs = new InMemoryFileOperationService();
            var gitRoot = "/repo";
            var worktreePath = "/worktree";
            fs.CreateDirectory(gitRoot);
            fs.CreateDirectory(fs.CombinePath(gitRoot, ".husky"));
            fs.CreateDirectory(worktreePath);

            var captured = new List<string>();
            var opsMock = new Mock<IWorktreePipelineOperations>();
            opsMock.Setup(x => x.ExecuteGitCommandAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((_, args, _) => captured.Add(args))
                .ReturnsAsync(new GitCommandResult { Success = true });

            await using var middleware = new WorktreeConfigMiddleware(
                fs,
                new Lazy<IWorktreePipelineOperations>(() => opsMock.Object));
            var context = new WorktreeCreateContext {
                AgentId = AgentId.From("test-agent"),
                GitRoot = DirectoryPath.From(gitRoot),
                WorktreePath = DirectoryPath.From(worktreePath),
                OriginalCwd = DirectoryPath.From(gitRoot),
                Options = new WorktreeOptions(),
            };

            await middleware.InvokeAsync(context, static (_, _) => Task.CompletedTask, default);
            return captured;
        } finally {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS", previous);
        }
    }
}