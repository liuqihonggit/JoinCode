namespace JoinCode.Agents.Tests.Swarm;

/// <summary>蜂群权限护栏测试 — pending 回调超时清理、路由有界等待超时捕获。</summary>
/// <remarks>与写入 JCC_SWARM_FORMATION 的用例同集合串行，避免并行窗口读到被污染的总开关。</remarks>
[Collection("SwarmFormationFlags")]
public sealed class SwarmPermissionGuardrailTests {
    [Fact]
    public async Task PendingCallbacks_ExpiredAfterLeaderTimeout_ArePruned() {
        var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        var clock = new Mock<IClockService>();
        clock.Setup(c => c.GetUtcNow()).Returns(() => now);
        await using var service = new SwarmPermissionCallbackService(new Mock<IMailbox>().Object, clock: clock.Object);
        var request = service.CreatePermissionRequest(
            ToolName.Parse("shell"),
            ToolUseId.From("tool-1"),
            [],
            "run shell",
            null);
        service.RegisterPermissionCallback(new SwarmPermissionCallback {
            RequestId = request.Id,
            ToolUseId = ToolUseId.From("tool-1"),
            OnAllow = (_, _, _) => Task.CompletedTask,
            OnReject = _ => Task.CompletedTask
        });
        Assert.Equal(1, service.PendingRequestCount);
        Assert.Equal(1, service.PendingCallbackCount);

        var ttl = FeatureFlagCatalog.GetTimeSpan("SwarmWorkerHandler.LeaderResponseTimeoutMs");
        if (ttl <= TimeSpan.Zero) ttl = TimeSpan.FromSeconds(30);
        now = now.Add(ttl + TimeSpan.FromSeconds(1));
        var pruned = service.PruneExpiredPending();

        Assert.Equal(1, pruned);
        Assert.Equal(0, service.PendingRequestCount);
        Assert.Equal(0, service.PendingCallbackCount);
        Assert.Null(service.GetPendingRequest(request.Id));
    }

    [Fact]
    public async Task Router_RequestProcessorTimeout_IsCaughtAndLoggedWithoutUnobservedException() {
        var processor = new Mock<ISwarmPermissionRequestProcessor>();
        processor.Setup(p => p.ProcessRequestAsync(It.IsAny<SwarmPermissionRequestData>(), It.IsAny<CancellationToken>()))
            .Returns(new TaskCompletionSource<bool>().Task);
        await using var router = new SwarmPermissionMessageRouter(
            new Mock<IMailbox>().Object,
            new Mock<ISwarmPermissionCallbackHandler>().Object,
            processor.Object,
            new Mock<IAgentMessageRouteLoopFactory>().Object);
        var data = new SwarmPermissionRequestData {
            RequestId = RequestId.New(),
            ToolName = "shell",
            ToolUseId = ToolUseId.From("tool-1"),
            Description = "run shell",
            WorkerAgentId = AgentId.From("worker-1")
        };
        var message = new CoordinatorMessage {
            FromAgentId = AgentId.From("worker-1"),
            ToAgentId = AgentId.From("coordinator"),
            MessageType = SwarmPermissionMessageType.PermissionRequest.ToValue(),
            Content = RelaxedJsonSerializer.Serialize(data, SwarmJsonContext.Default)
        };

        await router.ProcessRequestWithTimeoutAsync(message, CancellationToken.None, TimeSpan.FromMilliseconds(50))
            .WaitAsync(TimeSpan.FromSeconds(15));

        processor.Verify(p => p.ProcessRequestAsync(It.IsAny<SwarmPermissionRequestData>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}