namespace Sync.Tests.ToolHandlers;

/// <summary>DSG080 B5：7 个 swarm_* 工具 — 主代理可用、总开关与蜜蜂隔离 fail-closed、入参映射与结果格式。</summary>
public sealed class SwarmToolHandlersTests {
    private static readonly SessionId TestSession = SessionId.From("session-swarm-tool-test");
    private static IDisposable Scope(SessionId? sessionId, bool bee = false) {
        var ctx = new SubAgentContext {
            AgentId = AgentId.From("agent-swarm-tool-test"),
            Role = bee ? AgentRole.Executor : AgentRole.Coordinator,
            Task = "swarm tool test",
            SessionId = sessionId,
            SwarmContext = bee
                ? new SwarmRuntimeContext {
                    SwarmId = SwarmId.From("swarm_B1_1_test"),
                    NodeId = BeeNodeId.From("n1"),
                    Batch = 1,
                    Variant = "code",
                    Boundaries = new SwarmBoundaries { AllowedPaths = ["src/**"] }
                }
                : null
        };
        return ctx.EnterScope();
    }

    private static T WithEnv<T>(string? formation, string? isolation, Func<T> action) {
        var previousFormation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        var previousIsolation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", formation);
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION", isolation);
        try {
            return action();
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previousFormation);
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION", previousIsolation);
        }
    }

    private static async Task WithEnvAsync(string? formation, string? isolation, Func<Task> action) {
        var previousFormation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        var previousIsolation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", formation);
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION", isolation);
        try {
            await action();
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previousFormation);
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION", previousIsolation);
        }
    }

    private static async Task<T> WithEnvAsync<T>(string? formation, string? isolation, Func<Task<T>> action) {
        var previousFormation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        var previousIsolation = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", formation);
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION", isolation);
        try {
            return await action().ConfigureAwait(true);
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previousFormation);
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_ROLE_ISOLATION", previousIsolation);
        }
    }

    private static Dictionary<string, JsonElement> BoundariesJson() {
        using var doc = JsonDocument.Parse("""{"allowed_paths":["src/**"],"forbidden_paths":["docs/**"],"project":"w2","docs":"read-only"}""");
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    [Fact]
    public async Task AllTools_WhenSwitchOff_FailClosedWithSwarmDisabled() {
        var service = new Mock<ISwarmService>();
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession);

        await WithEnvAsync(null, null, async () => {
            var results = new[] {
                await handler.SpawnSwarmAsync(scope_items: ["s"], boundaries: BoundariesJson(), acceptance_items: ["a"], nodes: [new SwarmNodeInput { Id = "n1", Objective = "o", Verification = "v" }]).ConfigureAwait(true),
                await handler.BatchSwarmsAsync(specs: [new SwarmSpecInput { ScopeItems = ["s"], AcceptanceItems = ["a"] }]).ConfigureAwait(true),
                await handler.ListSwarmsAsync().ConfigureAwait(true),
                await handler.SwarmStatusAsync("swarm_B1_1_test").ConfigureAwait(true),
                await handler.WaitSwarmAsync().ConfigureAwait(true),
                await handler.ControlSwarmAsync("swarm_B1_1_test", "status").ConfigureAwait(true),
                await handler.DeleteSwarmAsync("swarm_B1_1_test").ConfigureAwait(true),
            };

            foreach (var result in results) {
                Assert.True(result.IsError);
                Assert.Contains("[SWARM_DISABLED]", result.GetTextContent());
            }
        });

        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AllTools_WhenInvokedByBee_FailClosedWithToolNotPermitted() {
        var service = new Mock<ISwarmService>();
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession, bee: true);

        await WithEnvAsync("1", "1", async () => {
            var results = new[] {
                await handler.SpawnSwarmAsync(scope_items: ["s"], boundaries: BoundariesJson(), acceptance_items: ["a"], nodes: [new SwarmNodeInput { Id = "n1", Objective = "o", Verification = "v" }]).ConfigureAwait(true),
                await handler.BatchSwarmsAsync(specs: [new SwarmSpecInput { ScopeItems = ["s"], AcceptanceItems = ["a"] }]).ConfigureAwait(true),
                await handler.ListSwarmsAsync().ConfigureAwait(true),
                await handler.SwarmStatusAsync("swarm_B1_1_test").ConfigureAwait(true),
                await handler.WaitSwarmAsync().ConfigureAwait(true),
                await handler.ControlSwarmAsync("swarm_B1_1_test", "status").ConfigureAwait(true),
                await handler.DeleteSwarmAsync("swarm_B1_1_test").ConfigureAwait(true),
            };

            foreach (var result in results) {
                Assert.True(result.IsError);
                Assert.Contains("[TOOL_NOT_PERMITTED]", result.GetTextContent());
            }
        });

        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SpawnSwarmAsync_ParsesBoundariesAndNodes_ReturnsAcceptedSwarmId() {
        var service = new Mock<ISwarmService>();
        AtomicTaskSpec? captured = null;
        SessionId? capturedSession = null;
        var swarmId = SwarmId.From("swarm_B2_1_tool");
        service.Setup(s => s.SubmitAsync(It.IsAny<AtomicTaskSpec>(), It.IsAny<SessionId>(), It.IsAny<CancellationToken>()))
            .Callback<AtomicTaskSpec, SessionId, CancellationToken>((spec, session, _) => {
                captured = spec;
                capturedSession = session;
            })
            .ReturnsAsync(new SwarmSubmitResult { Accepted = true, SwarmId = swarmId, State = SwarmLifecycleState.Queued, Shadow = true, Message = "shadow persisted" });
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession);

        var result = await WithEnvAsync("1", "1", () => handler.SpawnSwarmAsync(
            batch: 2,
            scope_items: ["实现 A", "实现 B"],
            boundaries: BoundariesJson(),
            acceptance_items: ["A 测试通过", "B 测试通过"],
            out_of_scope: ["不做 C"],
            constraints: ["零警告"],
            depends_on: ["swarm_B1_1_prev"],
            model: "model-x",
            variant: "code",
            nodes: [
                new SwarmNodeInput {
                    Id = "impl",
                    Objective = "实现 A",
                    Verification = "测试通过",
                    DependsOn = ["probe"],
                    AllowedPaths = ["src/a/**"],
                    Constraints = ["只改 a"],
                }
            ]));

        Assert.False(result.IsError);
        Assert.Contains("accepted=true", result.GetTextContent());
        Assert.Contains("swarm_id=swarm_B2_1_tool", result.GetTextContent());
        Assert.Contains("shadow=true", result.GetTextContent());
        Assert.Equal(TestSession, capturedSession);
        Assert.NotNull(captured);
        Assert.Equal(2, captured.Batch);
        Assert.Equal(["src/**"], captured.Boundaries.AllowedPaths);
        Assert.Equal(["docs/**"], captured.Boundaries.ForbiddenPaths);
        Assert.Equal("w2", captured.Boundaries.Project);
        Assert.Equal("read-only", captured.Boundaries.Docs);
        Assert.Equal("model-x", captured.Model);
        Assert.Equal("code", captured.Variant);
        Assert.Equal(["swarm_B1_1_prev"], captured.DependsOn);
        Assert.Single(captured.Nodes);
        Assert.Equal("impl", captured.Nodes[0].Id);
        Assert.Equal(["probe"], captured.Nodes[0].DependsOn);
        Assert.Equal(["src/a/**"], captured.Nodes[0].AllowedPaths);
    }

    [Fact]
    public async Task SpawnSwarmAsync_Rejected_ReturnsSwarmRejectedError() {
        var service = new Mock<ISwarmService>();
        service.Setup(s => s.SubmitAsync(It.IsAny<AtomicTaskSpec>(), It.IsAny<SessionId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SwarmSubmitResult { Accepted = false, Message = "cycle detected" });
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession);

        var result = await WithEnvAsync("1", "1", () => handler.SpawnSwarmAsync(
            scope_items: ["s"],
            boundaries: BoundariesJson(),
            acceptance_items: ["a"],
            nodes: [new SwarmNodeInput { Id = "n1", Objective = "o", Verification = "v" }]));

        Assert.True(result.IsError);
        Assert.Contains("[SWARM_REJECTED]", result.GetTextContent());
        Assert.Contains("cycle detected", result.GetTextContent());
    }

    [Fact]
    public async Task BatchSwarmsAsync_MapsNestedSpecs_FormatsPerSwarmResults() {
        var service = new Mock<ISwarmService>();
        IReadOnlyList<AtomicTaskSpec>? captured = null;
        service.Setup(s => s.SubmitBatchAsync(It.IsAny<IReadOnlyList<AtomicTaskSpec>>(), It.IsAny<SessionId>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<AtomicTaskSpec>, SessionId, CancellationToken>((specs, _, _) => captured = specs)
            .ReturnsAsync([
                new SwarmSubmitResult { Accepted = true, SwarmId = SwarmId.From("swarm_B1_1_a"), State = SwarmLifecycleState.Running, Message = "ok" },
                new SwarmSubmitResult { Accepted = false, Message = "overlap" }
            ]);
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession);

        var result = await WithEnvAsync("1", "1", () => handler.BatchSwarmsAsync([
            new SwarmSpecInput {
                Batch = 1,
                ScopeItems = ["A"],
                AcceptanceItems = ["a"],
                Boundaries = new SwarmBoundariesInput { AllowedPaths = ["src/a/**"], ForbiddenPaths = ["src/b/**"] },
                Nodes = [new SwarmNodeInput { Id = "na", Objective = "oa", Verification = "va" }]
            },
            new SwarmSpecInput {
                Batch = 1,
                ScopeItems = ["B"],
                AcceptanceItems = ["b"],
                Boundaries = new SwarmBoundariesInput { AllowedPaths = ["src/b/**"] },
                Nodes = [new SwarmNodeInput { Id = "nb", Objective = "ob", Verification = "vb" }]
            }
        ]));

        Assert.False(result.IsError);
        Assert.Contains("accepted_count=1/2", result.GetTextContent());
        Assert.Contains("swarm_id=swarm_B1_1_a", result.GetTextContent());
        Assert.Contains("message=overlap", result.GetTextContent());
        Assert.NotNull(captured);
        Assert.Equal(2, captured.Count);
        Assert.Equal(["src/a/**"], captured[0].Boundaries.AllowedPaths);
        Assert.Equal(["src/b/**"], captured[0].Boundaries.ForbiddenPaths);
        Assert.Equal("na", captured[0].Nodes[0].Id);
        Assert.Equal(["src/b/**"], captured[1].Boundaries.AllowedPaths);
    }

    [Fact]
    public async Task ListAndStatus_FormatRecordsAndNodes() {
        var service = new Mock<ISwarmService>();
        var record = new SwarmRecord {
            SwarmId = SwarmId.From("swarm_B1_2_list"),
            SessionId = TestSession,
            Batch = 1,
            State = SwarmLifecycleState.Running,
            Shadow = true,
            Spec = new AtomicTaskSpec { ScopeItems = ["scope"], AcceptanceItems = ["acc"] },
            ChangedFiles = ["src/a.cs"],
            Nodes = [
                new SwarmBeeRecord { NodeId = BeeNodeId.From("impl"), Status = SwarmBeeState.Completed, Variant = "code", Attempt = 1, AgentId = AgentId.From("agent-1"), ChangedFiles = ["src/a.cs"] },
                new SwarmBeeRecord { NodeId = BeeNodeId.From("old"), Status = SwarmBeeState.Replaced, Variant = "code", Attempt = 1 }
            ]
        };
        service.Setup(s => s.ListAsync(TestSession, It.IsAny<CancellationToken>()))
            .ReturnsAsync([record]);
        service.Setup(s => s.GetAsync(record.SwarmId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(record);
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession);

        await WithEnvAsync("1", "1", async () => {
            var list = await handler.ListSwarmsAsync().ConfigureAwait(true);
            Assert.False(list.IsError);
            Assert.Contains("swarms=1", list.GetTextContent());
            Assert.Contains("nodes=1/1", list.GetTextContent());
            Assert.Contains("changed_files=1", list.GetTextContent());

            var status = await handler.SwarmStatusAsync("swarm_B1_2_list").ConfigureAwait(true);
            Assert.False(status.IsError);
            Assert.Contains("state=Running", status.GetTextContent());
            Assert.Contains("node=impl status=Completed", status.GetTextContent());
            Assert.Contains("agent=agent-1", status.GetTextContent());
            Assert.Contains("files=src/a.cs", status.GetTextContent());
        });

        var missing = await WithEnvAsync("1", "1", () => handler.SwarmStatusAsync(""));
        Assert.True(missing.IsError);
        Assert.Contains("swarm_id 不能为空", missing.GetTextContent());
    }

    [Fact]
    public async Task WaitSwarmAsync_PassesBeeFilterToService_FormatsEvents() {
        var service = new Mock<ISwarmService>();
        BeeNodeId? capturedBee = null;
        IReadOnlyList<SwarmId>? capturedFilter = null;
        service.Setup(s => s.WaitAsync(TestSession, It.IsAny<IReadOnlyList<SwarmId>?>(), 5000, It.IsAny<CancellationToken>(), It.IsAny<BeeNodeId?>()))
            .Callback<SessionId, IReadOnlyList<SwarmId>?, int, CancellationToken, BeeNodeId?>((_, ids, _, _, bee) => {
                capturedFilter = ids;
                capturedBee = bee;
            })
            .ReturnsAsync(new SwarmWaitResult {
                Pending = true,
                Events = [new SwarmEvent {
                    Sequence = 3,
                    Kind = SwarmEventKinds.BeeCompleted,
                    SwarmId = SwarmId.From("swarm_B3_1_wait"),
                    NodeId = BeeNodeId.From("impl"),
                    Summary = "bee done"
                }]
            });
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession);

        var result = await WithEnvAsync("1", "1", () => handler.WaitSwarmAsync("swarm_B3_1_wait", "impl", 5000));

        Assert.False(result.IsError);
        Assert.Contains("pending=true events=1", result.GetTextContent());
        Assert.Contains("seq=3", result.GetTextContent());
        Assert.Contains("node=impl", result.GetTextContent());
        Assert.Equal("impl", capturedBee?.Value);
        Assert.NotNull(capturedFilter);
        Assert.Equal("swarm_B3_1_wait", capturedFilter[0].Value);
    }

    [Fact]
    public async Task ControlAndDelete_MapResultToSuccessOrError() {
        var service = new Mock<ISwarmService>();
        SwarmControlRequest? captured = null;
        var swarmId = SwarmId.From("swarm_B4_1_ctrl");
        service.Setup(s => s.ControlAsync(swarmId, It.IsAny<SwarmControlRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SwarmId, SwarmControlRequest, CancellationToken>((_, request, _) => captured = request)
            .ReturnsAsync(new SwarmControlResult { Success = true, Message = "replaced", AffectedNodeIds = ["impl"] });
        service.Setup(s => s.DeleteAsync(swarmId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        service.Setup(s => s.DeleteAsync(SwarmId.From("swarm_B4_1_missing"), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var handler = new SwarmToolHandlers(service.Object);
        using var scope = Scope(TestSession);

        await WithEnvAsync("1", "1", async () => {
            var control = await handler.ControlSwarmAsync("swarm_B4_1_ctrl", "replace", node_ids: ["impl"], reason: "failed").ConfigureAwait(true);
            Assert.False(control.IsError);
            Assert.Contains("success=true affected=impl", control.GetTextContent());
            Assert.NotNull(captured);
            Assert.Equal("replace", captured.Action);
            Assert.Equal(["impl"], captured.NodeIds);
            Assert.Equal("failed", captured.Reason);

            var deleted = await handler.DeleteSwarmAsync("swarm_B4_1_ctrl").ConfigureAwait(true);
            Assert.False(deleted.IsError);
            Assert.Contains("deleted=true", deleted.GetTextContent());

            var missingError = await handler.ControlSwarmAsync("", "status").ConfigureAwait(true);
            Assert.True(missingError.IsError);
            var missingDelete = await handler.DeleteSwarmAsync("swarm_B4_1_missing").ConfigureAwait(true);
            Assert.True(missingDelete.IsError);
            Assert.Contains("deleted=false", missingDelete.GetTextContent());
        });
        service.Verify(s => s.DeleteAsync(swarmId, It.IsAny<CancellationToken>()), Times.Once);
        service.Verify(s => s.DeleteAsync(SwarmId.From("swarm_B4_1_missing"), It.IsAny<CancellationToken>()), Times.Once);
        service.Verify(s => s.ControlAsync(swarmId, It.IsAny<SwarmControlRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        service.VerifyNoOtherCalls();
    }
}