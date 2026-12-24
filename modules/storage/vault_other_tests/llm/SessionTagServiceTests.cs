// 测试使用真实文件系统创建临时工作目录
#pragma warning disable JCC9002

namespace Core.Tests.LLM;

[SuppressMessage("FileSystemAbstraction", "JCC9001", Justification = "会话标签服务测试需直接访问文件系统验证持久化")]

public sealed class SessionTagServiceTests {
    private static SessionTagService CreateService() {
        var tempPath = Path.Combine(Path.GetTempPath(), $"tag_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);
        var fileOp = new InMemoryFileOperationService();
        return new SessionTagService(Options.Create(new MemdirOptions { StoragePath = tempPath }), fileOp);
    }

    [Fact]
    public async Task FreshService_InitializeLoadsPersistedTags_AndDoesNotOverwriteOtherSessions() {
        var tempPath = Path.Combine(Path.GetTempPath(), $"tag_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);
        var fileOp = new InMemoryFileOperationService();
        var options = Options.Create(new MemdirOptions { StoragePath = tempPath });

        var first = new SessionTagService(options, fileOp);
        await first.InitializeAsync();
        first.AddTag(SessionId.From("session1"), "persisted");
        await first.DisposeAsync();

        var second = new SessionTagService(options, fileOp);
        await second.InitializeAsync();
        second.GetTags(SessionId.From("session1")).Should().Contain("persisted", "新进程首次访问应加载磁盘快照");
        second.AddTag(SessionId.From("session2"), "new");
        await second.DisposeAsync();

        var third = new SessionTagService(options, fileOp);
        await third.InitializeAsync();
        third.GetTags(SessionId.From("session1")).Should().Contain("persisted", "新增标签不能覆盖其他会话的持久化标签");
        third.GetTags(SessionId.From("session2")).Should().Contain("new");
        await third.DisposeAsync();
    }

    [Fact]
    public async Task AddTag_ShouldAddTag() {
        await using var service = CreateService();

        var added = service.AddTag(SessionId.From("session1"), "important");

        added.Should().BeTrue();
        service.GetTags(SessionId.From("session1")).Should().Contain("important");
    }

    [Fact]
    public async Task AddTag_SameTagTwice_ShouldReturnFalse() {
        await using var service = CreateService();

        service.AddTag(SessionId.From("session1"), "important");
        var added = service.AddTag(SessionId.From("session1"), "important");

        added.Should().BeFalse();
        service.GetTags(SessionId.From("session1")).Should().HaveCount(1);
    }

    [Fact]
    public async Task AddTag_EmptySessionId_ShouldThrow() {
        await using var service = CreateService();

        var act = () => service.AddTag(SessionId.Empty, "tag");

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task AddTag_NullTag_ShouldThrow() {
        await using var service = CreateService();

        var act = () => service.AddTag(SessionId.From("session1"), null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task RemoveTag_ShouldRemoveTag() {
        await using var service = CreateService();
        service.AddTag(SessionId.From("session1"), "important");

        var removed = service.RemoveTag(SessionId.From("session1"), "important");

        removed.Should().BeTrue();
        service.GetTags(SessionId.From("session1")).Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveTag_NonExistentTag_ShouldReturnFalse() {
        await using var service = CreateService();

        var removed = service.RemoveTag(SessionId.From("session1"), "nonexistent");

        removed.Should().BeFalse();
    }

    [Fact]
    public async Task GetTags_UnknownSession_ShouldReturnEmpty() {
        await using var service = CreateService();

        service.GetTags(SessionId.From("unknown")).Should().BeEmpty();
    }

    [Fact]
    public async Task GetTags_ShouldBeSorted() {
        await using var service = CreateService();

        service.AddTag(SessionId.From("session1"), "zebra");
        service.AddTag(SessionId.From("session1"), "alpha");
        service.AddTag(SessionId.From("session1"), "middle");

        var tags = service.GetTags(SessionId.From("session1"));
        tags.Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task GetAllTags_ShouldReturnAllSessions() {
        await using var service = CreateService();

        service.AddTag(SessionId.From("session1"), "tag1");
        service.AddTag(SessionId.From("session2"), "tag2");

        var allTags = service.GetAllTags();
        allTags.Should().ContainKey("session1");
        allTags.Should().ContainKey("session2");
    }

    [Fact]
    public async Task AddTag_CaseInsensitive_ShouldNotDuplicate() {
        await using var service = CreateService();

        service.AddTag(SessionId.From("session1"), "Important");
        var added = service.AddTag(SessionId.From("session1"), "important");

        added.Should().BeFalse();
        service.GetTags(SessionId.From("session1")).Should().HaveCount(1);
    }

    [Fact]
    public async Task RemoveTag_WhenLastTagRemoved_ShouldRemoveSession() {
        await using var service = CreateService();
        service.AddTag(SessionId.From("session1"), "only-tag");

        service.RemoveTag(SessionId.From("session1"), "only-tag");

        service.GetTags(SessionId.From("session1")).Should().BeEmpty();
        service.GetAllTags().Should().NotContainKey("session1");
    }
}