namespace Core.Agents.Tests.Unit.Agents;

/// <summary>DSG080 B4：蜂群编队下发守卫 — 蜜蜂必须是叶子，非法配置 fail-closed。</summary>
/// <remarks>用例临时写进程级环境变量 JCC_SWARM_FORMATION；读该开关的蜂群测试同属 SwarmFormationFlags 集合串行执行。</remarks>
[Collection("SwarmFormationFlags")]
public sealed class SwarmFormationGuardMiddlewareTests {
    private static MiddlewareDelegate<UnifiedSpawnContext> CountingNext(Action onNext) => (_, _) => {
        onNext();
        return Task.CompletedTask;
    };

    private static SwarmRuntimeContext BeeContext(string variant = "code") => new() {
        SwarmId = JoinCode.Abstractions.Ids.SwarmId.From("swarm_B1_1_test"),
        NodeId = BeeNodeId.From("n1"),
        Batch = 1,
        Variant = variant,
        Boundaries = new SwarmBoundaries { AllowedPaths = ["src/**"] }
    };

    [Fact]
    public async Task InvokeAsync_ValidBee_PassesAndInvokesNext() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");
        try {
            var called = false;
            await using var mw = new SwarmFormationGuardMiddleware();
            var ctx = new UnifiedSpawnContext {
                Task = "bee task",
                IsMainAgent = false,
                SpawnOptions = new AgentSpawnOptions {
                    Description = "bee",
                    Prompt = "do",
                    Role = AgentRole.Executor,
                    Variant = ExecutorVariant.Code,
                    SwarmContext = BeeContext()
                }
            };
            await mw.InvokeAsync(ctx, CountingNext(() => called = true), default);
            called.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
        }
    }

    [Fact]
    public async Task InvokeAsync_ForbiddenWhitelistOrRoleOrReadOnlyWorktree_FailsClosed() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");
        try {
            await using var mw = new SwarmFormationGuardMiddleware();
            var forbiddenTool = new UnifiedSpawnContext {
                Task = "bee",
                SpawnOptions = new AgentSpawnOptions {
                    Description = "bee",
                    Prompt = "do",
                    Role = AgentRole.Executor,
                    Variant = ExecutorVariant.Code,
                    AllowedTools = ["read_file", "swarm_spawn"],
                    SwarmContext = BeeContext()
                }
            };
            var ex1 = await Assert.ThrowsAsync<InvalidOperationException>(() => mw.InvokeAsync(forbiddenTool, CountingNext(() => { }), default));
            ex1.Message.Should().Contain("[SWARM_AUDIT]");

            var wrongRole = new UnifiedSpawnContext {
                Task = "bee",
                SpawnOptions = new AgentSpawnOptions {
                    Description = "bee",
                    Prompt = "do",
                    Role = AgentRole.Coordinator,
                    Variant = ExecutorVariant.Code,
                    SwarmContext = BeeContext()
                }
            };
            var ex2 = await Assert.ThrowsAsync<InvalidOperationException>(() => mw.InvokeAsync(wrongRole, CountingNext(() => { }), default));
            ex2.Message.Should().Contain("[SWARM_AUDIT]");

            var readOnlyWorktree = new UnifiedSpawnContext {
                Task = "bee",
                SpawnOptions = new AgentSpawnOptions {
                    Description = "bee",
                    Prompt = "do",
                    Role = AgentRole.Executor,
                    Variant = ExecutorVariant.Search,
                    IsolationMode = AgentIsolationMode.Worktree,
                    SwarmContext = BeeContext("search")
                }
            };
            var ex3 = await Assert.ThrowsAsync<InvalidOperationException>(() => mw.InvokeAsync(readOnlyWorktree, CountingNext(() => { }), default));
            ex3.Message.Should().Contain("[SWARM_AUDIT]");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
        }
    }

    [Fact]
    public async Task InvokeAsync_WhenMasterSwitchOff_StillAuditsInFlightBee() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "0");
        try {
            await using var mw = new SwarmFormationGuardMiddleware();
            var ctx = new UnifiedSpawnContext {
                Task = "bee",
                SpawnOptions = new AgentSpawnOptions {
                    Description = "bee",
                    Prompt = "do",
                    Role = AgentRole.Coordinator,
                    Variant = ExecutorVariant.Code,
                    SwarmContext = BeeContext()
                }
            };
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => mw.InvokeAsync(ctx, CountingNext(() => { }), default));
            ex.Message.Should().Contain("[SWARM_AUDIT]");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
        }
    }

    [Fact]
    public async Task InvokeAsync_NonBeeSpawn_Unaffected() {
        var called = false;
        await using var mw = new SwarmFormationGuardMiddleware();
        var ctx = new UnifiedSpawnContext {
            Task = "plain",
            IsMainAgent = false,
            SpawnOptions = new AgentSpawnOptions {
                Description = "plain",
                Prompt = "do",
                Role = AgentRole.Coordinator,
                Variant = ExecutorVariant.Code
            }
        };
        await mw.InvokeAsync(ctx, CountingNext(() => called = true), default);
        called.Should().BeTrue();
    }
}