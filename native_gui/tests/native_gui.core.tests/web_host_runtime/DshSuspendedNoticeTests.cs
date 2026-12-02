namespace JoinCode.Gui.Tests.WebHost;

/// <summary>
/// 睡眠恢复旁白（ADR 0177 需求⑤）：用户睡醒看到"任务已运行 3 小时"会以为要超时了，
/// 而活跃预算其实只走了几分钟 —— 宿主必须主动把这句"AI 已感知"说出来。
/// <para>本组测试钉住的是：引擎事件真的被宿主接住、真的落成会话事件、措辞与 TUI 同源。</para>
/// </summary>
public sealed class DshSuspendedNoticeTests {
    /// <summary>建带 journal 的服务容器</summary>
    private static DshHostServices NewServices() => new(new InMemoryFileSystem());

    /// <summary>建一个可订阅的会话（journal 需要真实会话承载事件）</summary>
    private static async Task<string> CreateSessionAsync(DshHostServices services) {
        services.Sessions.AttachTranscripts(new State.TranscriptService(new InMemoryFileSystem(), "/test/sessions"));
        var workspace = Path.Combine(Path.GetTempPath(), "dsh-notice-demo");
        var created = await services.Sessions.CreateAsync(null, workspace, "deepseek", "deepseek-v4-pro", CancellationToken.None);
        return (created ?? throw new Xunit.Sdk.XunitException("session/create 失败")).SessionId;
    }

    /// <summary>
    /// 只带睡眠事件的最小会话桩 — 接口的默认事件实现不会被 Moq 拦截，
    /// 用真实字段事件才能验证"宿主真的订阅到了"。
    /// </summary>
    private static EventedChatSessionHandle EventedSession() => new();

    [Fact]
    public async Task AttachEngine_SuspendedDetected_PublishesNoticeToOpenSession() {
        var services = NewServices();
        var sessionId = await CreateSessionAsync(services);
        services.Streams.Observe(sessionId, -1, 0);

        using var lease = services.Streams.Subscribe(sessionId, "test-stream", _ => Task.CompletedTask);
        var engine = EventedSession();
        services.AttachEngine(engine.Session);

        services.Streams.OpenSessionIds().Should().Contain(sessionId, "订阅后该会话应处于打开状态");
        engine.Suspend(TimeSpan.FromHours(3));
        await services.SuspendedNoticeTask;

        services.LastNoticeError.Should().BeNull("旁白发布不该抛");
        var events = await services.Journal.LoadAsync(sessionId, CancellationToken.None);
        var notice = events.Should().ContainSingle(evt => evt.Type == "session/notice").Subject;
        notice.Data.GetProperty("text").GetString().Should().Be(
            "检测到系统睡眠/挂起 3小时0分钟：这段时间已从后台任务活跃计时中剔除，正在运行的任务不会因睡眠被判超时。");
        notice.Data.GetProperty("gapSeconds").GetInt32().Should().Be(10_800);
        notice.Data.GetProperty("source").GetString().Should().Be("runtime-clock");
    }

    [Fact]
    public async Task SuspendedDetected_Without_OpenSession_DoesNotThrow() {
        // 没订阅者时事件无处可发：不能因此让时钟回调线程炸掉（引擎那边还在跑后台任务）
        var services = NewServices();
        var engine = EventedSession();
        services.AttachEngine(engine.Session);

        engine.Suspend(TimeSpan.FromMinutes(42));
        await services.SuspendedNoticeTask;

        services.Streams.OpenSessionIds().Should().BeEmpty();
    }

    [Fact]
    public async Task ReattachEngine_MovesSubscription_ToNewEngine() {
        // 重连/重初始化时若不解绑，同一件事会被广播两次（用户看到两条一样的旁白）
        var services = NewServices();
        var sessionId = await CreateSessionAsync(services);
        services.Streams.Observe(sessionId, -1, 0);

        using var lease = services.Streams.Subscribe(sessionId, "test-stream", _ => Task.CompletedTask);
        var first = EventedSession();
        var second = EventedSession();
        services.AttachEngine(first.Session);
        services.AttachEngine(second.Session);

        first.Suspend(TimeSpan.FromHours(1));
        await services.SuspendedNoticeTask;

        var events = await services.Journal.LoadAsync(sessionId, CancellationToken.None);
        events.Should().NotContain(evt => evt.Type == "session/notice", "旧引擎已解绑，不该再投递");

        second.Suspend(TimeSpan.FromHours(2));
        await services.SuspendedNoticeTask;

        var afterSecond = await services.Journal.LoadAsync(sessionId, CancellationToken.None);
        afterSecond.Should().ContainSingle(evt => evt.Type == "session/notice", "新引擎的旁白只该来一条");
    }
}

/// <summary>
/// 带真实事件字段的会话桩 — 只用于验证宿主订阅，其余成员一律不支持。
/// <para>为什么不用 Moq：<c>IJccChatSession.SuspendedDetected</c> 有默认空实现（add/remove 空），
/// Moq 拦不住它，<c>Raise</c> 也就永远不会到达宿主 —— 那种"测试通过"是假的。</para>
/// </summary>
internal sealed class EventedChatSessionHandle {
    /// <summary>供宿主订阅的会话门面</summary>
    public IJccChatSession Session { get; } = new EventedChatSession();

    /// <summary>模拟一次睡眠恢复</summary>
    /// <param name="gap">被剔除的时间缺口</param>
    public void Suspend(TimeSpan gap) => ((EventedChatSession)Session).RaiseSuspended(gap);

    private sealed class EventedChatSession : IJccChatSession {
        public event Action<TimeSpan>? SuspendedDetected;

        public event EventHandler<ThemeKind>? ThemeChanged {
            add { }
            remove { }
        }

        public event Action? ExitRequested {
            add { }
            remove { }
        }

        public Func<string, bool>? SlashConfirmHandler { get; set; }

        public Func<PermissionConfirmationRequest, Task<PermissionConfirmationDecision>>? PermissionConfirmationHandler { get; set; }

        public Func<QuestionItem, Task<AskUserQuestionResult>>? AskUserQuestionDialogCallback { get; set; }

        /// <summary>模拟时钟报告缺口</summary>
        /// <param name="gap">被剔除的时间缺口</param>
        public void RaiseSuspended(TimeSpan gap) => SuspendedDetected?.Invoke(gap);

        public bool IsReady => false;

        public ITranscriptService? TranscriptService => null;

        public string CurrentVendor => "test";

        public string CurrentModelId => "test";

        public IReadOnlyDictionary<string, IReadOnlyList<string>> VendorModelMap =>
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        public EffortLevel EffortLevel => EffortLevel.Auto;

        public float? Temperature => null;

        public int? MaxTokens => null;

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public IAsyncEnumerable<ChatStreamEvent> StreamAsync(string message, CancellationToken cancellationToken = default) =>
            EmptyEvents();

        public Task<string> ExecuteSlashCommandAsync(string input, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Empty);

        public Task<IReadOnlyList<ApiMessageRecord>> GetMessagesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApiMessageRecord>>([]);

        public Task ClearHistoryAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<RewindResult> RewindLastTurnAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("测试桩不支持撤回");

        public void RefreshVendorModelMap() { }

        public void SwitchSession(string sessionId) { }

        public Task LoadHistoryAsync(IReadOnlyList<EngineHistoryMessage> messages, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task SetModelAsync(string modelId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetVendorAsync(string vendor, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetEffortLevelAsync(EffortLevel effortLevel, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetSystemPromptAsync(string systemPrompt, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetTemperatureAsync(float temperature, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetMaxTokensAsync(int maxTokens, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public IReadOnlyList<SlashCommandMetadata> GetAvailableSlashCommands() => [];

        public Task<IReadOnlyList<ToolSummary>> GetAvailableToolsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ToolSummary>>([]);

        public void UpdateToolBlacklist(HashSet<string> blacklistedTools) { }

        public void UpdateProtectedDrives(HashSet<string> protectedDrives) { }

        public Task<ToolResult> ExecuteToolAsync(string toolName, Dictionary<string, JsonElement> arguments, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("测试桩不支持直接执行工具");

        public Task<ToolInfo?> GetToolInfoAsync(string toolName, CancellationToken cancellationToken = default) =>
            Task.FromResult<ToolInfo?>(null);

        public Task SetPermissionModeAsync(PermissionMode mode, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ThemeKind> GetThemeAsync(CancellationToken cancellationToken = default) => Task.FromResult(ThemeKind.Auto);

        public Task SetThemeAsync(ThemeKind theme, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private static async IAsyncEnumerable<ChatStreamEvent> EmptyEvents() {
            await Task.CompletedTask;
            yield break;
        }
    }
}
