namespace Core.Tests.Query.Perception;

/// <summary>
/// PerceptionSession — 有界收集、零内容零注入、间隔提示与必达去重（ADR 0217）。
/// </summary>
public sealed class PerceptionSessionTests {
    [Fact]
    public async Task CollectAsync_EmptySources_ReturnsEmptySnapshot() {
        var session = new PerceptionSession([], backgroundAlreadyInjected: false);

        var snapshot = await session.CollectAsync();

        snapshot.Handles.Should().BeEmpty();
        snapshot.Events.Should().BeEmpty();
        snapshot.UnavailableSources.Should().BeEmpty();
        session.Consume(snapshot).Should().BeEmpty();
    }

    [Fact]
    public async Task Consume_RunningHandle_RendersOnceUntilRenotify() {
        var source = new StubPerceptionSource {
            Result = new PerceptionSourceResult {
                Handles = [new PerceptionHandle {
                    HandleId = HandleId.From("tooltask-1a2b3c4d"),
                    Kind = PerceptionSourceKind.Background,
                    Subject = "等 CI PR#738",
                    ElapsedText = "12m34s",
                    ActiveElapsed = TimeSpan.FromSeconds(754),
                }],
            },
        };
        var session = new PerceptionSession([source], backgroundAlreadyInjected: false);

        var first = session.Consume(await session.CollectAsync());
        var second = session.Consume(await session.CollectAsync());

        first.Should().Contain("<perception>").And.Contain("tooltask-1a2b3c4d");
        second.Should().BeEmpty();
    }

    [Fact]
    public async Task Consume_BackgroundAlreadyInjected_SkipsBackgroundHandles() {
        var source = new StubPerceptionSource {
            Result = new PerceptionSourceResult {
                Handles = [new PerceptionHandle {
                    HandleId = HandleId.From("PID 4242"),
                    Kind = PerceptionSourceKind.Background,
                    Subject = "dotnet build",
                    ElapsedText = "30s",
                    ActiveElapsed = TimeSpan.FromSeconds(30),
                }],
            },
        };
        var session = new PerceptionSession([source], backgroundAlreadyInjected: true);

        session.Consume(await session.CollectAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task CollectAsync_SourceTimeout_DegradesToUnknown() {
        var source = new StubPerceptionSource { Delay = TimeSpan.FromSeconds(5) };
        var session = new PerceptionSession([source], backgroundAlreadyInjected: false);

        var snapshot = await session.CollectAsync();

        snapshot.UnavailableSources.Should().Contain("stub");
        session.Consume(snapshot).Should().Contain("本轮不可用");
    }

    [Fact]
    public async Task Consume_MustDeliverEvent_RendersOncePerEventId() {
        var source = new StubPerceptionSource {
            Result = new PerceptionSourceResult {
                Events = [new PerceptionEvent {
                    EventId = "hook:test:1",
                    Kind = PerceptionSourceKind.Hook,
                    Severity = PerceptionEventSeverity.MustDeliver,
                    Text = "钩子执行失败：exit 1",
                }],
            },
        };
        var session = new PerceptionSession([source], backgroundAlreadyInjected: false);

        var first = session.Consume(await session.CollectAsync());
        var second = session.Consume(await session.CollectAsync());

        first.Should().Contain("必达").And.Contain("钩子执行失败");
        session.HasPendingMustDeliver.Should().BeFalse();
        second.Should().BeEmpty();
    }

    [Fact]
    public async Task Consume_EventMarkerPreservedInCompressedContext_SuppressesRepump() {
        var source = new StubPerceptionSource {
            Result = new PerceptionSourceResult {
                Events = [new PerceptionEvent {
                    EventId = "alarm:ci-pr738",
                    Marker = "alarm:ci-pr738",
                    Kind = PerceptionSourceKind.Notification,
                    Severity = PerceptionEventSeverity.MustNotify,
                    Text = "PR#738 仍需关注",
                }],
            },
        };
        var session = new PerceptionSession([source], false,
            marker => marker == "jcc-alarm:alarm:ci-pr738");

        var result = session.Consume(await session.CollectAsync());

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Consume_EventMarkerAbsent_RendersMarkerForCompression() {
        var source = new StubPerceptionSource {
            Result = new PerceptionSourceResult {
                Events = [new PerceptionEvent {
                    EventId = "alarm:ci-pr738",
                    Marker = "alarm:ci-pr738",
                    Kind = PerceptionSourceKind.Notification,
                    Severity = PerceptionEventSeverity.MustNotify,
                    Text = "PR#738 仍需关注",
                }],
            },
        };
        var session = new PerceptionSession([source], false, _ => false);

        var result = session.Consume(await session.CollectAsync());

        result.Should().Contain("PR#738 仍需关注");
        result.Should().Contain("jcc-alarm:alarm:ci-pr738");
    }

    [Fact]
    public void ObserveModelOutput_ForwardsToInterestedSources_AndIsolatesFailures() {
        var received = string.Empty;
        var faulty = new FaultyLlmSource();
        var observer = new RecordingLlmSource(content => received = content ?? string.Empty);
        var session = new PerceptionSession([faulty, observer], backgroundAlreadyInjected: false);

        session.ObserveModelOutput("SITUATION_INTENT: relevant=yes; precondition=ready");

        received.Should().Be("SITUATION_INTENT: relevant=yes; precondition=ready");
    }

    /// <summary>可控感知源 — 用于超时、句柄与事件场景。</summary>
    private sealed class StubPerceptionSource : IPerceptionSource {
        public string Name => "stub";

        public PerceptionSourceKind Kind => PerceptionSourceKind.Background;

        public PerceptionSourceResult Result { get; init; } = PerceptionSourceResult.Empty;

        public TimeSpan Delay { get; init; }

        public async Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
            if (Delay > TimeSpan.Zero) {
                await Task.Delay(Delay, cancellationToken);
            }

            return Result;
        }
    }

    private sealed class RecordingLlmSource(Action<string?> onOutput) : IPerceptionSource, ILlmOutputPerceptionSource {
        public string Name => "recording-llm";
        public PerceptionSourceKind Kind => PerceptionSourceKind.System;
        public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(PerceptionSourceResult.Empty);
        public void ObserveModelOutput(string? content) => onOutput(content);
    }

    private sealed class FaultyLlmSource : IPerceptionSource, ILlmOutputPerceptionSource {
        public string Name => "faulty-llm";
        public PerceptionSourceKind Kind => PerceptionSourceKind.System;
        public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(PerceptionSourceResult.Empty);
        public void ObserveModelOutput(string? content) => throw new InvalidOperationException("模拟源解析失败");
    }
}