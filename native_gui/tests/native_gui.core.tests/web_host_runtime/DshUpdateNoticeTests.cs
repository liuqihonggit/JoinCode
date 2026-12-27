namespace JoinCode.Gui.Tests.WebHost;

/// <summary>启动更新旁白（ADR 0254）：GUI 启动检查发现新版本时，无会话先暂存、首个会话流就绪后补发 session/notice。</summary>
public sealed class DshUpdateNoticeTests {
    private static DshHostServices NewServices() => new(new InMemoryFileSystem());

    private static async Task<string> CreateSessionAsync(DshHostServices services) {
        services.Sessions.AttachTranscripts(new State.TranscriptService(new InMemoryFileSystem(), "/test/sessions"));
        var workspace = Path.Combine(Path.GetTempPath(), "dsh-update-notice-demo");
        var created = await services.Sessions.CreateAsync(null, workspace, "deepseek", "deepseek-v4-pro", CancellationToken.None);
        return (created ?? throw new Xunit.Sdk.XunitException("session/create 失败")).SessionId;
    }

    [Fact]
    public async Task PublishUpdateNotice_NoOpenSession_QueuesUntilFlush() {
        var services = NewServices();
        var sessionId = await CreateSessionAsync(services);
        services.Streams.Observe(sessionId, -1, 0);

        await services.PublishUpdateNoticeAsync("发现新版本 9.9.9 — 运行 /upgrade 更新");

        var before = await services.Journal.LoadAsync(sessionId, CancellationToken.None);
        before.Should().NotContain(evt => evt.Type == "session/notice", "没有打开会话时旁白只能暂存");

        using var lease = services.Streams.Subscribe(sessionId, "test-stream", _ => Task.CompletedTask);
        await services.FlushPendingUpdateNoticeAsync();

        var events = await services.Journal.LoadAsync(sessionId, CancellationToken.None);
        var notice = events.Should().ContainSingle(evt => evt.Type == "session/notice").Subject;
        notice.Data.GetProperty("text").GetString().Should().Be("发现新版本 9.9.9 — 运行 /upgrade 更新");
        notice.Data.GetProperty("source").GetString().Should().Be("updater");
    }

    [Fact]
    public async Task PublishUpdateNotice_OpenSession_PublishesImmediately() {
        var services = NewServices();
        var sessionId = await CreateSessionAsync(services);
        services.Streams.Observe(sessionId, -1, 0);
        using var lease = services.Streams.Subscribe(sessionId, "test-stream", _ => Task.CompletedTask);

        await services.PublishUpdateNoticeAsync("新版本 9.9.9 已下载");

        var events = await services.Journal.LoadAsync(sessionId, CancellationToken.None);
        var notice = events.Should().ContainSingle(evt => evt.Type == "session/notice").Subject;
        notice.Data.GetProperty("text").GetString().Should().Be("新版本 9.9.9 已下载");
    }
}
