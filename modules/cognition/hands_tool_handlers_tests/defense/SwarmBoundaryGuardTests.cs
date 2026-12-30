namespace Core.Tests;

/// <summary>
/// DSG080 B4：写防御链蜂群边界步骤 — 蜜蜂按 allowed_paths/forbidden_paths 归一化到 worktree 根判定越界。
/// </summary>
public class SwarmBoundaryGuardTests {
    private static WriteDefenseService CreateService() {
        var fs = new PhysicalFileSystem();
        var cache = new FileStateCache();
        return new WriteDefenseService(
            new SecretGuardNode(),
            new FileBackupNode(fs),
            new WriteNotifyNode(fs),
            new SandboxGuardNode(),
            new FileStateGuardNode(fs, cache),
            new FormatValidatorNode(fs),
            fs: fs);
    }

    private static SubAgentContext CreateBeeContext(string worktree, string variant = "code") {
        return new SubAgentContext {
            AgentId = AgentId.From("agent-bee-test"),
            Role = AgentRole.Executor,
            Task = "bee task",
            WorktreePath = worktree,
            SwarmContext = new JoinCode.Abstractions.Models.Goal.SwarmRuntimeContext {
                SwarmId = SwarmId.From("swarm_B1_1_test"),
                NodeId = BeeNodeId.From("n1"),
                Batch = 1,
                Variant = variant,
                Boundaries = new JoinCode.Abstractions.Models.Goal.SwarmBoundaries {
                    AllowedPaths = ["src/**"],
                    ForbiddenPaths = ["src/secret/**"]
                }
            }
        };
    }

    [Fact]
    public async Task GuardSwarmBoundary_AllowsAllowedPath_AndDeniesOutsideOrForbidden() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");
        try {
            var service = CreateService();
            var root = Path.Combine(Path.GetTempPath(), "swarm-boundary-test");
            var ctx = CreateBeeContext(root);
            using var scope = ctx.EnterScope();

            var allowed = await service.GuardSwarmBoundary(new WriteDefenseContext {
                OriginalPath = Path.Combine(root, "src", "app.cs"),
                ResolvedPath = Path.Combine(root, "src", "app.cs"),
                Operation = FileOperationType.Write,
                OperationLabel = "writing"
            }, CancellationToken.None);
            allowed.Should().BeNull();

            var forbidden = await service.GuardSwarmBoundary(new WriteDefenseContext {
                OriginalPath = Path.Combine(root, "src", "secret", "key.txt"),
                ResolvedPath = Path.Combine(root, "src", "secret", "key.txt"),
                Operation = FileOperationType.Write,
                OperationLabel = "writing"
            }, CancellationToken.None);
            forbidden.Should().NotBeNull();
            forbidden!.IsError.Should().BeTrue();
            forbidden.Diagnostic.Should().NotBeNull();
            forbidden.Diagnostic!.FormattedMessage.Should().Contain("[BOUNDARY_DENIED]");

            var outside = await service.GuardSwarmBoundary(new WriteDefenseContext {
                OriginalPath = Path.Combine(root, "README.md"),
                ResolvedPath = Path.Combine(root, "README.md"),
                Operation = FileOperationType.Write,
                OperationLabel = "writing"
            }, CancellationToken.None);
            outside.Should().NotBeNull();
            outside!.IsError.Should().BeTrue();
            outside.Diagnostic.Should().NotBeNull();
            outside.Diagnostic!.FormattedMessage.Should().Contain("[BOUNDARY_DENIED]");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
        }
    }

    [Fact]
    public async Task GuardSwarmBoundary_WhenMasterSwitchOff_StillDeniesInFlightBee() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "0");
        try {
            var service = CreateService();
            var root = Path.Combine(Path.GetTempPath(), "swarm-boundary-test-off");
            using var scope = CreateBeeContext(root).EnterScope();
            var result = await service.GuardSwarmBoundary(new WriteDefenseContext {
                OriginalPath = Path.Combine(root, "README.md"),
                ResolvedPath = Path.Combine(root, "README.md"),
                Operation = FileOperationType.Write,
                OperationLabel = "writing"
            }, CancellationToken.None);
            result.Should().NotBeNull();
            result!.IsError.Should().BeTrue();
            result.Diagnostic.Should().NotBeNull();
            result.Diagnostic!.FormattedMessage.Should().Contain("[BOUNDARY_DENIED]");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
        }
    }

    [Fact]
    public async Task GuardSwarmBoundary_SkipsForMainOrNonBee() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");
        try {
            var service = CreateService();
            using var scope = SubAgentContext.Current?.EnterScope() ?? EmptyScope();
            var result = await service.GuardSwarmBoundary(new WriteDefenseContext {
                OriginalPath = Path.Combine(Path.GetTempPath(), "anywhere.txt"),
                ResolvedPath = Path.Combine(Path.GetTempPath(), "anywhere.txt"),
                Operation = FileOperationType.Write,
                OperationLabel = "writing"
            }, CancellationToken.None);
            result.Should().BeNull();
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
        }
    }

    private static IDisposable EmptyScope() => new NoopDisposable();

    private sealed class NoopDisposable : IDisposable {
        public void Dispose() { }
    }
}