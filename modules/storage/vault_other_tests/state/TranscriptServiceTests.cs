#pragma warning disable JCC3010, JCC3011, JCC3012
namespace State.Tests;

public sealed class TranscriptServiceTests : IDisposable {
    private static readonly string s_summaryRoot = Path.Combine(Path.GetTempPath(), "transcript-summary-tests");
    private readonly IFileSystem _fs = TestFileSystem.Current;
    private readonly TranscriptService _service;
    private bool _disposed;

    public TranscriptServiceTests() {
        _service = new TranscriptService(_fs, "/test/transcript/");
    }

    [Fact]
    public async Task AppendEntryAsync_Should_Create_Jsonl_File() {
        var entry = NewEntry("user", "Hello world");

        await _service.AppendEntryAsync(SessionId.From("session-1"), entry).ConfigureAwait(true);

        var filePath = "/test/transcript/session-1/transcript.jsonl";
        Assert.True(_fs.FileExists(filePath));

        var json = await _fs.ReadAllTextAsync(filePath).ConfigureAwait(true);
        Assert.Contains("Hello world", json);
    }

    [Fact]
    public async Task AppendEntryAsync_Should_Override_SessionId() {
        var entry = NewEntry("user", "test", sessionId: SessionId.From("wrong"));

        await _service.AppendEntryAsync(SessionId.From("correct-session"), entry).ConfigureAwait(true);

        var transcript = await _service.LoadTranscriptAsync(SessionId.From("correct-session")).ConfigureAwait(true);
        Assert.Single(transcript);
        Assert.Equal(SessionId.From("correct-session"), transcript[0].SessionId);
    }

    [Fact]
    public async Task AppendEntriesAsync_Should_Write_Multiple_Lines() {
        var entries = new List<TranscriptEntry>
        {
            NewEntry("user", "Hello"),
            NewEntry("assistant", "Hi there"),
            NewEntry("user", "How are you?")
        };

        await _service.AppendEntriesAsync(SessionId.From("session-2"), entries).ConfigureAwait(true);

        var transcript = await _service.LoadTranscriptAsync(SessionId.From("session-2")).ConfigureAwait(true);
        Assert.Equal(3, transcript.Count);
        Assert.Equal("Hello", transcript[0].Content);
        Assert.Equal("Hi there", transcript[1].Content);
        Assert.Equal("How are you?", transcript[2].Content);
    }

    [Fact]
    public async Task AppendEntriesAsync_With_Empty_List_Should_Not_Create_File() {
        await _service.AppendEntriesAsync(SessionId.From("session-empty"), []).ConfigureAwait(true);

        Assert.False(await _service.TranscriptExistsAsync(SessionId.From("session-empty")).ConfigureAwait(true));
    }

    [Fact]
    public async Task LoadTranscriptAsync_Should_Return_Empty_For_Nonexistent_Session() {
        var transcript = await _service.LoadTranscriptAsync(SessionId.From("nonexistent")).ConfigureAwait(true);

        Assert.Empty(transcript);
    }

    [Fact]
    public async Task LoadTranscriptAsync_Should_Read_Valid_Jsonl_Lines() {
        var filePath = "/test/transcript/malformed/transcript.jsonl";
        _fs.CreateDirectory("/test/transcript/malformed");
        var line = RelaxedJsonSerializer.Serialize(new TranscriptEntry { SessionId = SessionId.From("malformed"), Role = "user", Content = "ok", Timestamp = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) }, TranscriptJsonlContext.Default);
        await _fs.WriteAllTextAsync(filePath, line + "\n").ConfigureAwait(true);

        var transcript = await _service.LoadTranscriptAsync(SessionId.From("malformed")).ConfigureAwait(true);

        Assert.Single(transcript);
        Assert.Equal("ok", transcript[0].Content);
    }

    /// <summary>存量兼容：仅存在旧 .json(JSON 数组)的会话仍可读取（零迁移可用）。</summary>
    [Fact]
    public async Task LoadTranscriptAsync_Should_Read_Legacy_Json_Array() {
        var filePath = "/test/transcript/legacy-array/transcript.json";
        _fs.CreateDirectory("/test/transcript/legacy-array");
        var json = "[{\"sessionId\":\"legacy-array\",\"role\":\"user\",\"content\":\"legacy-ok\",\"timestamp\":\"2025-01-01T00:00:00Z\"}]";
        await _fs.WriteAllTextAsync(filePath, json).ConfigureAwait(true);

        var transcript = await _service.LoadTranscriptAsync(SessionId.From("legacy-array")).ConfigureAwait(true);

        Assert.Single(transcript);
        Assert.Equal("legacy-ok", transcript[0].Content);
    }

    [Fact]
    public async Task ListTranscriptsAsync_Should_Return_Summaries() {
        await _service.AppendEntriesAsync(SessionId.From("list-1"), [NewEntry("user", "First")]).ConfigureAwait(true);
        await _service.AppendEntriesAsync(SessionId.From("list-2"), [NewEntry("user", "Second"), NewEntry("assistant", "Reply")]).ConfigureAwait(true);

        var summaries = await _service.ListTranscriptsAsync().ConfigureAwait(true);

        Assert.Equal(2, summaries.Count);
        Assert.Contains(summaries, s => s.SessionId == SessionId.From("list-1") && s.MessageCount == 1);
        Assert.Contains(summaries, s => s.SessionId == SessionId.From("list-2") && s.MessageCount == 2);
    }

    [Fact]
    public async Task ListTranscriptsAsync_Should_Respect_Limit() {
        for (var i = 0; i < 5; i++) {
            await _service.AppendEntryAsync(SessionId.From($"limit-{i}"), NewEntry("user", $"msg {i}")).ConfigureAwait(true);
        }

        var summaries = await _service.ListTranscriptsAsync(limit: 3).ConfigureAwait(true);

        Assert.Equal(3, summaries.Count);
    }

    [Fact]
    public async Task ListTranscriptsAsync_Should_Be_Ordered_By_LastModified() {
        await _service.AppendEntryAsync(SessionId.From("older"), NewEntry("user", "old")).ConfigureAwait(true);

        // 等待时间戳变化 - 使用 SpinWait 替代 Task.Delay 反模式
        var olderTime = _fs.GetLastWriteTimeUtc("/test/transcript/older/transcript.jsonl");
        SpinWait.SpinUntil(() => DateTime.UtcNow > olderTime, TimeSpan.FromMilliseconds(100));

        await _service.AppendEntryAsync(SessionId.From("newer"), NewEntry("user", "new")).ConfigureAwait(true);

        var summaries = await _service.ListTranscriptsAsync().ConfigureAwait(true);

        Assert.Equal(SessionId.From("newer"), summaries[0].SessionId);
        Assert.Equal(SessionId.From("older"), summaries[1].SessionId);
    }

    /// <summary>Only selected bodies are opened, with enumeration order breaking timestamp ties.</summary>
    [Fact]
    public async Task ListTranscriptsAsync_Should_Open_Only_Top_N_Bodies() {
        var fs = CreateSummaryFileSystem("tie-z", "tie-a", "newest", "oldest");
        var modifiedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var selectedJsonl = SetUpSummaryFile(fs, SessionId.From("tie-z"), "transcript.jsonl", modifiedAt);
        var selectedJson = SetUpSummaryFile(fs, SessionId.From("newest"), "transcript.json", modifiedAt.AddDays(1));
        SetUpSummaryFile(fs, SessionId.From("tie-z"), "transcript.json", modifiedAt.AddDays(2));
        SetUpSummaryFile(fs, SessionId.From("tie-a"), "transcript.jsonl", modifiedAt);
        SetUpSummaryFile(fs, SessionId.From("oldest"), "transcript.json", modifiedAt.AddDays(-1));

        var firstLine = RelaxedJsonSerializer.Serialize(NewEntry("user", "first"), TranscriptJsonlContext.Default);
        var lastLine = RelaxedJsonSerializer.Serialize(NewEntry("assistant", new string('x', 81)), TranscriptJsonlContext.Default);
        var jsonl = string.Join("\r\n", firstLine, "  ", "invalid intermediate row", lastLine, "  ");
        var json = RelaxedJsonSerializer.Serialize<List<TranscriptEntry>>(
            [NewEntry("user", "legacy first"), NewEntry("assistant", "legacy last")], TranscriptJsonContext.Default);
        fs.Setup(f => f.CreateStream(selectedJsonl, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            .Returns(() => OpenSummaryBody(jsonl));
        fs.Setup(f => f.CreateStream(selectedJson, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            .Returns(() => OpenSummaryBody(json));
        await using var service = new TranscriptService(fs.Object, s_summaryRoot);

        var summaries = await service.ListTranscriptsAsync(limit: 2).ConfigureAwait(true);

        Assert.Equal(["newest", "tie-z"], summaries.Select(s => s.SessionId.Value));
        Assert.Equal([2, 3], summaries.Select(s => s.MessageCount));
        Assert.Equal(["legacy last", new string('x', 80) + "..."], summaries.Select(s => s.LastMessagePreview));
        Assert.Equal([modifiedAt.AddDays(1), modifiedAt], summaries.Select(s => s.LastModifiedAt));
        fs.Verify(f => f.CreateStream(selectedJsonl, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Times.Once);
        fs.Verify(f => f.CreateStream(selectedJson, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Times.Once);
        fs.Verify(f => f.CreateStream(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()), Times.Exactly(2));
    }

    /// <summary>Unreadable bodies and malformed tails retain their existing summary fallbacks.</summary>
    [Fact]
    public async Task ListTranscriptsAsync_Should_Keep_Summary_When_Body_Cannot_Be_Parsed() {
        var fs = CreateSummaryFileSystem("bad-tail", "unreadable", "bad-array");
        var modifiedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var badTail = SetUpSummaryFile(fs, SessionId.From("bad-tail"), "transcript.jsonl", modifiedAt);
        var unreadable = SetUpSummaryFile(fs, SessionId.From("unreadable"), "transcript.jsonl", modifiedAt);
        var badArray = SetUpSummaryFile(fs, SessionId.From("bad-array"), "transcript.json", modifiedAt);
        var validLine = RelaxedJsonSerializer.Serialize(NewEntry("user", "not the last row"), TranscriptJsonlContext.Default);
        fs.Setup(f => f.CreateStream(badTail, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            .Returns(() => OpenSummaryBody(validLine + "\ninvalid final row"));
        fs.Setup(f => f.CreateStream(unreadable, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            .Throws(new IOException("read failed"));
        fs.Setup(f => f.CreateStream(badArray, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            .Returns(() => OpenSummaryBody("invalid array"));
        await using var service = new TranscriptService(fs.Object, s_summaryRoot);

        var summaries = await service.ListTranscriptsAsync().ConfigureAwait(true);

        Assert.Equal(["bad-tail", "unreadable", "bad-array"], summaries.Select(s => s.SessionId.Value));
        Assert.Equal([2, 0, 0], summaries.Select(s => s.MessageCount));
        Assert.All(summaries, summary => Assert.Null(summary.LastMessagePreview));
    }

    /// <summary>Cancellation exceptions are not treated as unreadable directories or body failures.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ListTranscriptsAsync_Should_Propagate_Cancellation(bool duringMetadata) {
        using var cts = new CancellationTokenSource();
        var fs = CreateSummaryFileSystem("canceled");
        var transcript = SetUpSummaryFile(fs, SessionId.From("canceled"), "transcript.jsonl", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var canceled = new OperationCanceledException(cts.Token);
        if (duringMetadata) {
            fs.Setup(f => f.GetLastWriteTimeUtc(transcript)).Throws(canceled);
        } else {
            fs.Setup(f => f.CreateStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)).Throws(canceled);
        }
        await using var service = new TranscriptService(fs.Object, s_summaryRoot);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ListTranscriptsAsync(cancellationToken: cts.Token)).ConfigureAwait(true);

        Assert.Equal(cts.Token, exception.CancellationToken);
    }

    /// <summary>The selected JSONL body receives the list operation's cancellation token.</summary>
    [Fact]
    public async Task ListTranscriptsAsync_Should_Cancel_While_Reading_Jsonl() {
        using var cts = new CancellationTokenSource();
        var fs = CreateSummaryFileSystem("reading");
        var transcript = SetUpSummaryFile(fs, SessionId.From("reading"), "transcript.jsonl", DateTime.UnixEpoch);
        var body = new Mock<Stream>();
        body.SetupGet(s => s.CanRead).Returns(true);
        body.Setup(s => s.ReadAsync(It.IsAny<Memory<byte>>(), cts.Token)).Returns(() => {
            cts.Cancel();
            return ValueTask.FromCanceled<int>(cts.Token);
        });
        fs.Setup(f => f.CreateStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)).Returns(body.Object);
        await using var service = new TranscriptService(fs.Object, s_summaryRoot);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ListTranscriptsAsync(cancellationToken: cts.Token)).ConfigureAwait(true);

        Assert.Equal(cts.Token, exception.CancellationToken);
        body.Verify(s => s.ReadAsync(It.IsAny<Memory<byte>>(), cts.Token), Times.Once);
    }

    [Fact]
    public async Task DeleteTranscriptAsync_Should_Remove_File() {
        await _service.AppendEntryAsync(SessionId.From("to-delete"), NewEntry("user", "bye")).ConfigureAwait(true);

        Assert.True(await _service.TranscriptExistsAsync(SessionId.From("to-delete")).ConfigureAwait(true));

        var deleted = await _service.DeleteTranscriptAsync(SessionId.From("to-delete")).ConfigureAwait(true);

        Assert.True(deleted);
        Assert.False(await _service.TranscriptExistsAsync(SessionId.From("to-delete")).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeleteTranscriptAsync_Should_Return_False_For_Nonexistent() {
        var deleted = await _service.DeleteTranscriptAsync(SessionId.From("nonexistent")).ConfigureAwait(true);

        Assert.False(deleted);
    }

    [Fact]
    public async Task TranscriptExistsAsync_Should_Return_Correct_Status() {
        Assert.False(await _service.TranscriptExistsAsync(SessionId.From("no-such-session")).ConfigureAwait(true));

        await _service.AppendEntryAsync(SessionId.From("exists"), NewEntry("user", "hi")).ConfigureAwait(true);

        Assert.True(await _service.TranscriptExistsAsync(SessionId.From("exists")).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendEntryAsync_Should_Reject_Invalid_SessionId() {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _service.AppendEntryAsync(SessionId.From("../evil"), NewEntry("user", "hack"))).ConfigureAwait(true);
    }

    [Fact]
    public async Task AppendEntryAsync_Should_Append_To_Existing_File() {
        await _service.AppendEntryAsync(SessionId.From("append-test"), NewEntry("user", "first")).ConfigureAwait(true);
        await _service.AppendEntryAsync(SessionId.From("append-test"), NewEntry("assistant", "second")).ConfigureAwait(true);

        var transcript = await _service.LoadTranscriptAsync(SessionId.From("append-test")).ConfigureAwait(true);

        Assert.Equal(2, transcript.Count);
        Assert.Equal("first", transcript[0].Content);
        Assert.Equal("second", transcript[1].Content);
    }

    [Fact]
    public async Task TranscriptSummary_Should_Contain_Preview() {
        await _service.AppendEntryAsync(SessionId.From("preview-test"), NewEntry("assistant", "This is a long response that should be truncated in the preview")).ConfigureAwait(true);

        var summaries = await _service.ListTranscriptsAsync().ConfigureAwait(true);

        Assert.Single(summaries);
        var preview = summaries[0].LastMessagePreview;
        Assert.NotNull(preview);
        Assert.True(preview.Length <= 84);
    }

    [Fact]
    public async Task SaveSessionInfoAsync_Should_Create_Meta_File_And_Roundtrip() {
        var info = new SessionInfo { Id = "meta-1", ProjectPath = "/proj", CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };

        await _service.SaveSessionInfoAsync(SessionId.From("meta-1"), info).ConfigureAwait(true);

        var loaded = await _service.GetSessionInfoAsync(SessionId.From("meta-1")).ConfigureAwait(true);
        Assert.NotNull(loaded);
        Assert.Equal("meta-1", loaded.Id);
        Assert.Equal("/proj", loaded.ProjectPath);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), loaded.CreatedAt);
    }

    /// <summary>
    /// 复现 bug: SaveSessionInfoAsync 只写 meta.json 不建 transcript.jsonl，
    /// ListTranscriptsAsync 跳过无 transcript 文件的目录 → -c 找不到 -p 的会话。
    /// 修复: CliSession.InitializeAsync 应改用 EnsureSessionAsync。
    /// </summary>
    [Fact]
    public async Task SaveSessionInfoOnly_NoTranscript_ListTranscriptsSkipsIt() {
        var info = new SessionInfo { Id = "saveonly-1", ProjectPath = "/proj/saveonly", CreatedAt = DateTime.UtcNow };

        await _service.SaveSessionInfoAsync(SessionId.From("saveonly-1"), info).ConfigureAwait(true);

        Assert.True(_fs.FileExists("/test/transcript/saveonly-1/meta.json"));
        Assert.False(_fs.FileExists("/test/transcript/saveonly-1/transcript.jsonl"));
        var summaries = await _service.ListTranscriptsAsync().ConfigureAwait(true);
        Assert.DoesNotContain(summaries, s => s.SessionId == SessionId.From("saveonly-1"));
    }

    [Fact]
    public async Task GetSessionInfoAsync_Should_Return_Null_For_Nonexistent() {
        var info = await _service.GetSessionInfoAsync(SessionId.From("no-meta-session")).ConfigureAwait(true);
        Assert.Null(info);
    }

    [Fact]
    public async Task EnsureSessionAsync_Should_Create_Meta_And_Empty_Transcript() {
        var info = new SessionInfo {
            Id = "ensure-1",
            ProjectPath = "/proj/ensure",
            Vendor = "deepseek",
            ModelId = "test-model",
            CreatedAt = new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc),
        };

        var created = await _service.EnsureSessionAsync(SessionId.From("ensure-1"), info).ConfigureAwait(true);

        Assert.True(created);
        Assert.True(_fs.FileExists("/test/transcript/ensure-1/transcript.jsonl"));
        Assert.Empty(await _service.LoadTranscriptAsync(SessionId.From("ensure-1")).ConfigureAwait(true));
        var loaded = await _service.GetSessionInfoAsync(SessionId.From("ensure-1")).ConfigureAwait(true);
        Assert.NotNull(loaded);
        Assert.Equal("/proj/ensure", loaded.ProjectPath);
        var summary = Assert.Single(await _service.ListTranscriptsAsync().ConfigureAwait(true));
        Assert.Equal(SessionId.From("ensure-1"), summary.SessionId);
        Assert.Equal(0, summary.MessageCount);
    }

    [Fact]
    public async Task EnsureSessionAsync_Should_Be_Idempotent() {
        await _service.AppendEntryAsync(SessionId.From("ensure-2"), NewEntry("user", "existing")).ConfigureAwait(true);

        var created = await _service.EnsureSessionAsync(SessionId.From("ensure-2"), new SessionInfo { Id = "ensure-2", ProjectPath = "/other" }).ConfigureAwait(true);

        Assert.False(created);
        var transcript = await _service.LoadTranscriptAsync(SessionId.From("ensure-2")).ConfigureAwait(true);
        Assert.Single(transcript);
        Assert.Equal("existing", transcript[0].Content);
    }

    [Fact]
    public async Task DeleteTranscriptAsync_Should_Remove_Session_Directory() {
        await _service.AppendEntryAsync(SessionId.From("dir-delete"), NewEntry("user", "bye")).ConfigureAwait(true);
        await _service.SaveSessionInfoAsync(SessionId.From("dir-delete"), new SessionInfo { Id = "dir-delete", ProjectPath = "/p", CreatedAt = DateTime.UtcNow }).ConfigureAwait(true);

        Assert.True(await _service.TranscriptExistsAsync(SessionId.From("dir-delete")).ConfigureAwait(true));

        var deleted = await _service.DeleteTranscriptAsync(SessionId.From("dir-delete")).ConfigureAwait(true);

        Assert.True(deleted);
        Assert.False(await _service.TranscriptExistsAsync(SessionId.From("dir-delete")).ConfigureAwait(true));
        Assert.Null(await _service.GetSessionInfoAsync(SessionId.From("dir-delete")).ConfigureAwait(true));
    }

    /// <summary>迁移源1：旧扁平 .json(JSONL 行格式) → {id}/transcript.jsonl。</summary>
    [Fact]
    public async Task MigrateLegacyAsync_Should_Move_Flat_Jsonl_To_SessionDirectory() {
        var flatPath = "/test/transcript/legacy-migrate-1.json";
        await _fs.WriteAllTextAsync(flatPath, "{\"sessionId\":\"legacy-migrate-1\",\"role\":\"user\",\"content\":\"old-data\",\"timestamp\":\"2025-01-01T00:00:00Z\"}\n").ConfigureAwait(true);

        await _service.MigrateLegacyAsync().ConfigureAwait(true);

        var newPath = "/test/transcript/legacy-migrate-1/transcript.jsonl";
        Assert.True(_fs.FileExists(newPath));
        var content = await _fs.ReadAllTextAsync(newPath).ConfigureAwait(true);
        Assert.Contains("old-data", content);
        // 迁移后可正常读取（含写入时 SessionId 等字段）
        var loaded = await _service.LoadTranscriptAsync(SessionId.From("legacy-migrate-1")).ConfigureAwait(true);
        Assert.Single(loaded);
        Assert.Equal("old-data", loaded[0].Content);
    }

    /// <summary>迁移源2：子目录 transcript.json(JSON 数组) → 同目录 transcript.jsonl（ADR 0144 数组→JSONL）。</summary>
    [Fact]
    public async Task MigrateLegacyAsync_Should_Convert_SessionJsonArray_To_Jsonl() {
        _fs.CreateDirectory("/test/transcript/array-migrate");
        await _fs.WriteAllTextAsync("/test/transcript/array-migrate/transcript.json",
            "[{\"sessionId\":\"array-migrate\",\"role\":\"user\",\"content\":\"array-entry\",\"timestamp\":\"2025-06-01T00:00:00Z\"},{\"sessionId\":\"array-migrate\",\"role\":\"assistant\",\"content\":\"reply\",\"timestamp\":\"2025-06-01T00:00:01Z\"}]").ConfigureAwait(true);

        await _service.MigrateLegacyAsync().ConfigureAwait(true);

        var jsonlPath = "/test/transcript/array-migrate/transcript.jsonl";
        Assert.True(_fs.FileExists(jsonlPath));
        var loaded = await _service.LoadTranscriptAsync(SessionId.From("array-migrate")).ConfigureAwait(true);
        Assert.Equal(["array-entry", "reply"], loaded.Select(e => e.Content));
        // 幂等：旧 .json 保留（不删旧文件红线）
        Assert.True(_fs.FileExists("/test/transcript/array-migrate/transcript.json"));
    }

    [Fact]
    public async Task MigrateLegacyAsync_Should_Be_Idempotent() {
        var flatPath = "/test/transcript/legacy-migrate-2.json";
        await _fs.WriteAllTextAsync(flatPath, "{\"sessionId\":\"legacy-migrate-2\",\"role\":\"user\",\"content\":\"data\",\"timestamp\":\"2025-01-01T00:00:00Z\"}\n").ConfigureAwait(true);

        await _service.MigrateLegacyAsync().ConfigureAwait(true);
        await _service.MigrateLegacyAsync().ConfigureAwait(true);

        var newPath = "/test/transcript/legacy-migrate-2/transcript.jsonl";
        Assert.True(_fs.FileExists(newPath));
        // 幂等：重复迁移不产生重复条目
        var loaded = await _service.LoadTranscriptAsync(SessionId.From("legacy-migrate-2")).ConfigureAwait(true);
        Assert.Single(loaded);
    }

    [Fact]
    public async Task SaveCustomTitleAsync_Should_UpdateExistingMeta_And_PreserveFields() {
        var sessionId = SessionId.From("rename-meta-sync");
        await _service.SaveSessionInfoAsync(sessionId, new SessionInfo {
            Id = sessionId.Value, ProjectPath = "/repo", ProjectName = "repo", ModelId = "m1", Vendor = "v1",
            EnvironmentHost = "PC-A|Windows|X64|u", EnvironmentSignature = "py=3.12",
        }).ConfigureAwait(true);

        await _service.SaveCustomTitleAsync(sessionId, "  感知状态机  ").ConfigureAwait(true);

        var info = await _service.GetSessionInfoAsync(sessionId).ConfigureAwait(true);
        Assert.NotNull(info);
        Assert.Equal("感知状态机", info.CustomTitle);
        Assert.Equal("/repo", info.ProjectPath);
        Assert.Equal("m1", info.ModelId);
        Assert.Equal("PC-A|Windows|X64|u", info.EnvironmentHost);
        Assert.Equal("感知状态机", await _service.GetCustomTitleAsync(sessionId).ConfigureAwait(true));

        // 宿主补写 meta 未带标题时不得覆盖已写入的标题
        await _service.SaveSessionInfoAsync(sessionId, new SessionInfo { Id = sessionId.Value, ProjectPath = "/repo2" }).ConfigureAwait(true);
        var after = await _service.GetSessionInfoAsync(sessionId).ConfigureAwait(true);
        Assert.NotNull(after);
        Assert.Equal("感知状态机", after.CustomTitle);
        Assert.Equal("/repo2", after.ProjectPath);
    }

    [Fact]
    public async Task GetCustomTitleAsync_Should_FallbackToMetaCache() {
        var sessionId = SessionId.From("rename-meta-only");
        await _service.SaveSessionInfoAsync(sessionId, new SessionInfo { Id = sessionId.Value, CustomTitle = "仅元数据标题" }).ConfigureAwait(true);

        Assert.Equal("仅元数据标题", await _service.GetCustomTitleAsync(sessionId).ConfigureAwait(true));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveCustomTitleAsync(sessionId, "bad\ntitle")).ConfigureAwait(true);
    }

    /// <summary>Creates a filesystem whose summary directory enumeration is deterministic.</summary>
    private static Mock<IFileSystem> CreateSummaryFileSystem(params string[] sessionIds) {
        var fs = new Mock<IFileSystem>(MockBehavior.Strict);
        fs.Setup(f => f.DirectoryExists(s_summaryRoot)).Returns(true);
        fs.Setup(f => f.EnumerateDirectories(s_summaryRoot, "*", SearchOption.TopDirectoryOnly))
            .Returns(sessionIds.Select(id => Path.Combine(s_summaryRoot, id)).ToArray());
        fs.Setup(f => f.FileExists(It.IsAny<string>())).Returns(false);
        fs.Setup(f => f.GetCreationTimeUtc(It.IsAny<string>())).Returns(DateTime.UnixEpoch);
        return fs;
    }

    /// <summary>Registers the existence and last modification of a transcript without opening its body.</summary>
    private static string SetUpSummaryFile(Mock<IFileSystem> fs, SessionId sessionId, string fileName, DateTime modifiedAt) {
        var path = Path.Combine(s_summaryRoot, sessionId.Value, fileName);
        fs.Setup(f => f.FileExists(path)).Returns(true);
        fs.Setup(f => f.GetLastWriteTimeUtc(path)).Returns(modifiedAt);
        return path;
    }

    /// <summary>Opens a read-only UTF-8 body with no disk access.</summary>
    private static Stream OpenSummaryBody(string text) => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text), writable: false);

    private static TranscriptEntry NewEntry(string role, string content, SessionId? sessionId = null) {
        return new TranscriptEntry {
            SessionId = sessionId ?? SessionId.From("test"),
            Role = role,
            Content = content,
            Timestamp = DateTime.UtcNow
        };
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;

        _service.DisposeSafe();
    }
}
#pragma warning restore JCC3010, JCC3011, JCC3012