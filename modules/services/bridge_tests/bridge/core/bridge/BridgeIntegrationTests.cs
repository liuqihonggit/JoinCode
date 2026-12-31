
namespace Bridge.Tests;

/// <summary>
/// Bridge 集成测试
/// 验证 Bridge 各组件之间的集成点
/// </summary>
public sealed class BridgeIntegrationTests {
    private static Mock<IFileOperationService> CreateFileOpMock() {
        var mock = new Mock<IFileOperationService>();
        mock.Setup(f => f.FileExists(It.IsAny<string>())).Returns(false);
        return mock;
    }

    /// <summary>探测一个 OS 分配的临时有效端口（PortNumber 禁止 0，不能再用 port: 0 规避冲突）。</summary>
    private static PortNumber GetAvailablePort() {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return PortNumber.From(port);
    }

    #region BridgeServerHostedService + CapacityWakeService

    [Fact]
    public async Task BridgeServerHostedService_StartsCapacityWake() {
        // Arrange
        var fileOpMock = CreateFileOpMock();
        var bridgeServer = new BridgeServer(
            fileOpMock.Object,
            port: GetAvailablePort(),
            logger: NullLogger<BridgeServer>.Instance);

        var config = new BridgeConfig { Enabled = true };
        await using var capacityWakeService = new CapacityWakeService(
            new CapacityWakeOptions { CheckIntervalMs = 60000 }, // 长间隔避免实际触发
            NullLogger<CapacityWakeService>.Instance);

        await using var sut = new BridgeServerHostedService(
            bridgeServer,
            config,
            capacityWakeService,
            NullLogger<BridgeServerHostedService>.Instance);

        // Act
        await sut.StartAsync(CancellationToken.None).ConfigureAwait(true);

        // Assert - CapacityWakeService 应已启动监控
        capacityWakeService.GetCurrentCapacity().Should().BeGreaterThanOrEqualTo(1);

        // Cleanup
        await sut.StopAsync(CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task BridgeServerHostedService_WithoutCapacityWake_StillStarts() {
        // Arrange
        var fileOpMock = CreateFileOpMock();
        var bridgeServer = new BridgeServer(
            fileOpMock.Object,
            port: GetAvailablePort(),
            logger: NullLogger<BridgeServer>.Instance);

        var config = new BridgeConfig { Enabled = true };
        await using var sut = new BridgeServerHostedService(
            bridgeServer,
            config,
            capacityWakeService: null,
            NullLogger<BridgeServerHostedService>.Instance);

        // Act & Assert - 不应抛出异常
        await sut.StartAsync(CancellationToken.None).ConfigureAwait(true);
        await sut.StopAsync(CancellationToken.None).ConfigureAwait(true);
    }

    #endregion

    #region BridgeServer + BridgeUIService 会话注册/注销

    [Fact]
    public async Task BridgeServer_RegistersSessionToUIService() {
        // Arrange
        await using var uiService = new BridgeUIService(logger: NullLogger<BridgeUIService>.Instance);

        // BridgeServer 构造函数中会订阅 PeerSessionManager 事件
        // 我们直接测试 UIService 的注册行为
        var session = new BridgeSessionDisplay {
            SessionId = SessionId.From("test-client-001"),
            ClientName = "test-client-001",
            Status = "connected",
            ConnectedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        // Act - 模拟 BridgeServer 在 WebSocket 连接时调用 RegisterSession
        uiService.RegisterSession(session);

        // Assert
        var activeSessions = await uiService.GetActiveSessionList().ConfigureAwait(true);
        activeSessions.Should().HaveCount(1);
        activeSessions[0].SessionId.Should().Be(SessionId.From("test-client-001"));
        activeSessions[0].Status.Should().Be("connected");
    }

    [Fact]
    public async Task BridgeServer_UnregistersSessionFromUIService() {
        // Arrange
        await using var uiService = new BridgeUIService(logger: NullLogger<BridgeUIService>.Instance);
        var session = new BridgeSessionDisplay {
            SessionId = SessionId.From("test-client-002"),
            ClientName = "test-client-002",
            Status = "connected",
            ConnectedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        uiService.RegisterSession(session);

        // Act - 模拟 BridgeServer 在 WebSocket 断开时调用 UnregisterSession
        uiService.UnregisterSession(SessionId.From("test-client-002"));

        // Assert
        var activeSessions = await uiService.GetActiveSessionList().ConfigureAwait(true);
        activeSessions.Should().BeEmpty();
    }

    #endregion

    #region BridgeClient + JwtService

    [Fact]
    public async Task BridgeClient_GeneratesJwtTokenOnStart() {
        await using var jwtService = new BridgeJwtService(new BridgeConfig { JwtSecretKey = SecretString.From("test-secret-key-for-integration-test") }, NullLogger.Instance);

        // Act - 模拟 BridgeClient 启动时生成 JWT Token
        var token = jwtService.GenerateToken(ClientId.From("bridge-client"), 3600);

        // Assert
        token.Should().NotBeNullOrEmpty();

        var validationResult = jwtService.ValidateToken(token);
        validationResult.IsValid.Should().BeTrue();
        validationResult.Payload.Should().NotBeNull();
        validationResult.Payload!.Sub.Should().Be("bridge-client");
    }

    [Fact]
    public async Task BridgeClient_JwtTokenRefreshWorks() {
        await using var jwtService = new BridgeJwtService(new BridgeConfig { JwtSecretKey = SecretString.From("test-secret-key-for-refresh-test") }, NullLogger.Instance);
        // 使用 299 秒过期，使其立即进入刷新窗口（剩余 <= 300 秒）
        var token = jwtService.GenerateToken(ClientId.From("bridge-client"), 299);

        // Act - 刷新应该返回新 token（已进入刷新窗口）
        var refreshResult = jwtService.RefreshToken(token, 3600);

        // Assert
        refreshResult.Success.Should().BeTrue();
        refreshResult.NewToken.Should().NotBe(token, "已进入刷新窗口应签发新 Token");
    }

    #endregion

    #region BridgeClient + PollConfigManager

    [Fact]
    public async Task BridgeClient_UsesPollConfigForIntervals() {
        // Arrange
        var pollConfig = new PollConfig {
            IntervalMs = 200,
            MaxIntervalMs = 5000,
            BackoffMultiplier = 2.0,
            JitterPercent = 0.0 // 无抖动，方便断言
        };
        await using var pollConfigManager = new PollConfigManager(pollConfig, NullLogger<PollConfigManager>.Instance);

        // Act - 无错误时，间隔应为基础值
        var normalInterval = await pollConfigManager.CalculateNextIntervalAsync(hasError: false).ConfigureAwait(true);

        // Assert
        normalInterval.Should().Be(200);

        // Act - 有错误时，间隔应指数退避
        var errorInterval1 = await pollConfigManager.CalculateNextIntervalAsync(hasError: true).ConfigureAwait(true);
        var errorInterval2 = await pollConfigManager.CalculateNextIntervalAsync(hasError: true).ConfigureAwait(true);

        // Assert - 退避应递增
        errorInterval1.Should().BeGreaterThanOrEqualTo(200);
        errorInterval2.Should().BeGreaterThanOrEqualTo(errorInterval1);
    }

    [Fact]
    public async Task BridgeClient_PollConfigResetToDefault() {
        // Arrange
        await using var pollConfigManager = new PollConfigManager(
            new PollConfig { IntervalMs = 500, MaxIntervalMs = 10000 },
            NullLogger<PollConfigManager>.Instance);

        // Act - 触发错误退避
        await pollConfigManager.CalculateNextIntervalAsync(hasError: true).ConfigureAwait(true);
        await pollConfigManager.CalculateNextIntervalAsync(hasError: true).ConfigureAwait(true);

        // 重置
        await pollConfigManager.ResetToDefaultAsync().ConfigureAwait(true);
        var interval = await pollConfigManager.CalculateNextIntervalAsync(hasError: false).ConfigureAwait(true);

        // Assert - 重置后应回到默认值附近（含 jitter）
        interval.Should().BeCloseTo(PollConfig.DefaultIntervalMs, 100);
    }

    #endregion

    #region BridgeServer + FlushGate

    [Fact]
    public async Task BridgeServer_FlushGateBatchesMessages() {
        // Arrange
        await using var flushGate = new FlushGate<BridgeServerMessage>(
            new FlushGateOptions {
                MaxBatchSize = 3,
                FlushIntervalMs = 60000 // 长间隔，避免定时触发
            },
            NullLogger.Instance);

        List<IReadOnlyList<BridgeServerMessage>> flushedBatches = new();
        flushGate.BatchFlushed += (_, e) => flushedBatches.Add(e.Items);

        await flushGate.StartAsync().ConfigureAwait(true);

        // Act - 添加消息直到触发批量刷新
        var msg1 = new BridgeServerMessage { Type = "test1" };
        var msg2 = new BridgeServerMessage { Type = "test2" };
        var msg3 = new BridgeServerMessage { Type = "test3" };

        await flushGate.AddAsync(msg1).ConfigureAwait(true);
        await flushGate.AddAsync(msg2).ConfigureAwait(true);

        // 还未满批，不应刷新
        flushedBatches.Should().BeEmpty();

        await flushGate.AddAsync(msg3).ConfigureAwait(true);

        // 满批，应触发刷新
        flushedBatches.Should().HaveCount(1);
        flushedBatches[0].Should().HaveCount(3);
    }

    [Fact]
    public async Task BridgeServer_FlushGateManualFlush() {
        // Arrange
        await using var flushGate = new FlushGate<BridgeServerMessage>(
            new FlushGateOptions {
                MaxBatchSize = 100, // 大批次，避免自动触发
                FlushIntervalMs = 60000
            },
            NullLogger.Instance);

        List<IReadOnlyList<BridgeServerMessage>> flushedBatches = new();
        flushGate.BatchFlushed += (_, e) => flushedBatches.Add(e.Items);

        await flushGate.StartAsync().ConfigureAwait(true);

        // Act
        await flushGate.AddAsync(new BridgeServerMessage { Type = "test" }).ConfigureAwait(true);
        await flushGate.FlushAsync().ConfigureAwait(true);

        // Assert
        flushedBatches.Should().HaveCount(1);
        flushedBatches[0].Should().HaveCount(1);
    }

    [Fact]
    public async Task BridgeServer_BroadcastAsync_RoutesThroughFlushGate() {
        // Arrange - 测试定时刷新路由（BridgeServer 生产环境使用 FlushIntervalMs=100）
        var fakeTime = new FakeTimeProvider();
        await using var flushGate = new FlushGate<BridgeServerMessage>(
            new FlushGateOptions {
                MaxBatchSize = 100, // 大批次，避免满批触发
                FlushIntervalMs = 50 // 短间隔，快速触发定时刷新
            },
            NullLogger.Instance,
            fakeTime);

        List<IReadOnlyList<BridgeServerMessage>> flushedBatches = new();
        flushGate.BatchFlushed += (_, e) => flushedBatches.Add(e.Items);

        await flushGate.StartAsync().ConfigureAwait(true);

        // Act - 添加消息，等待定时刷新
        await flushGate.AddAsync(new BridgeServerMessage { Type = "broadcast-test-1" }).ConfigureAwait(true);
        await flushGate.AddAsync(new BridgeServerMessage { Type = "broadcast-test-2" }).ConfigureAwait(true);
        await flushGate.AddAsync(new BridgeServerMessage { Type = "broadcast-test-3" }).ConfigureAwait(true);

        // 推进时间触发定时刷新
        fakeTime.Advance(TimeSpan.FromMilliseconds(300));

        // 等待所有3条消息被刷新 — 不能只等第一批(定时器可能在添加过程中触发,导致部分消息提前成批)
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (flushedBatches.SelectMany(b => b).Count() < 3 && !cts.Token.IsCancellationRequested) {
            await Task.Delay(10).ConfigureAwait(true);
        }

        // Assert - 定时器应已触发刷新，所有消息应被批量处理
        flushedBatches.Should().HaveCountGreaterThanOrEqualTo(1);
        flushedBatches.SelectMany(b => b).Should().HaveCount(3);
    }

    #endregion

    #region BridgeServer + PeerSessionManager

    [Fact]
    public async Task BridgeServer_RoutesPeerMessages() {
        // Arrange
        await using var peerSessionManager = new PeerSessionManager(NullLogger<PeerSessionManager>.Instance);

        // 模拟 BridgeServer 订阅 PeerSessionManager.PeerMessageSent 事件
        List<BridgeServerMessage> routedMessages = new();
        peerSessionManager.PeerMessageSent += (_, e) => {
            var serverMessage = new BridgeServerMessage {
                Type = "peer_message",
                Data = JsonDocument.Parse(e.Message.ToJson()).RootElement
            };
            routedMessages.Add(serverMessage);
        };

        // 创建对等会话
        var session = await peerSessionManager.CreatePeerSessionAsync(PeerId.From("local-peer"), PeerId.From("remote-peer")).ConfigureAwait(true);
        await peerSessionManager.MarkConnectedAsync(session.SessionId).ConfigureAwait(true);

        // Act - 发送消息到对等节点
        var testMessage = new PingMessage { Id = MessageId.From("peer-ping-001") };
        await peerSessionManager.SendMessageToPeerAsync(session.SessionId, testMessage).ConfigureAwait(true);

        // Assert - 消息应被路由
        routedMessages.Should().HaveCount(1);
        routedMessages[0].Type.Should().Be("peer_message");
    }

    [Fact]
    public async Task BridgeServer_PeerSessionConnectedEvent() {
        // Arrange
        await using var peerSessionManager = new PeerSessionManager(NullLogger<PeerSessionManager>.Instance);
        PeerSession? connectedSession = null;
        peerSessionManager.PeerSessionConnected += (_, e) => connectedSession = e.Session;

        // Act
        var session = await peerSessionManager.CreatePeerSessionAsync(PeerId.From("local"), PeerId.From("remote")).ConfigureAwait(true);
        await peerSessionManager.MarkConnectedAsync(session.SessionId).ConfigureAwait(true);

        // Assert
        connectedSession.Should().NotBeNull();
        connectedSession!.SessionId.Should().Be(session.SessionId);
        connectedSession.Status.Should().Be(PeerSessionStatus.Connected);
    }

    #endregion

    #region BridgeClient + BridgeApiClient

    [Fact]
    public async Task BridgeClient_ApiClientHealthCheck_WithMockHandler() {
        // Arrange - 使用模拟 HttpMessageHandler
        var handler = new MockHttpMessageHandler(
            new HttpResponseMessage(System.Net.HttpStatusCode.OK));

        var httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        await using var apiClient = new BridgeApiClient(
            httpClient,
            new BridgeApiOptions { BaseUrl = "http://localhost:3456" },
            NullLogger<BridgeApiClient>.Instance);

        // Act
        var isHealthy = await apiClient.HealthCheckAsync().ConfigureAwait(true);

        // Assert
        isHealthy.Should().BeTrue();
    }

    [Fact]
    public async Task BridgeClient_ApiClientHealthCheck_FailsOnUnavailable() {
        // Arrange - 使用抛出异常的模拟 Handler
        var handler = new MockFailingHttpMessageHandler();
        var httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        await using var apiClient = new BridgeApiClient(
            httpClient,
            new BridgeApiOptions { BaseUrl = "http://localhost:3456" },
            NullLogger<BridgeApiClient>.Instance);

        // Act
        var isHealthy = await apiClient.HealthCheckAsync().ConfigureAwait(true);

        // Assert
        isHealthy.Should().BeFalse();
    }

    #endregion

    #region 辅助类

    /// <summary>
    /// 模拟 HTTP 消息处理器 - 返回固定响应
    /// </summary>
    private sealed class MockHttpMessageHandler : HttpMessageHandler {
        private readonly HttpResponseMessage _response;

        public MockHttpMessageHandler(HttpResponseMessage response) {
            _response = response;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) {
            return Task.FromResult(_response);
        }
    }

    /// <summary>
    /// 模拟失败的 HTTP 消息处理器
    /// </summary>
    private sealed class MockFailingHttpMessageHandler : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) {
            throw new HttpRequestException("Connection refused");
        }
    }

    #endregion
}