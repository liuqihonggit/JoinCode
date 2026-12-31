namespace Abs.Tests.SessionRouterTests;

[Collection(nameof(SessionRouterCollection))]
public sealed class SessionScopeTests {
    public SessionScopeTests() {
        _ = SessionRouter.ClearAsync();
    }
    [Fact]
    public async Task Register_ThenResolve_可获取() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = SessionRouter.GetOrCreateScope(sessionId);
        await using var goal = new Goal("测试目标");

        scope.Register(goal);
        scope.Count.Should().Be(1);
        scope.Resolve<Goal>(goal.ObjectId).Should().BeSameAs(goal);

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task Unregister_移除后不可获取() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = SessionRouter.GetOrCreateScope(sessionId);
        await using var goal = new Goal("测试目标");

        scope.Register(goal);
        scope.Unregister(goal.ObjectId).Should().BeTrue();
        scope.Count.Should().Be(0);
        scope.Resolve<Goal>(goal.ObjectId).Should().BeNull();

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task Resolve_类型不匹配_返回null() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = SessionRouter.GetOrCreateScope(sessionId);
        await using var goal = new Goal("测试目标");

        scope.Register(goal);
        scope.Resolve<Session>(goal.ObjectId).Should().BeNull();

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task GetAll_ByObjectType_按类型分桶() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = SessionRouter.GetOrCreateScope(sessionId);
        await using var goal1 = new Goal("目标1");
        await using var goal2 = new Goal("目标2");
        await using var session = new Session();

        scope.Register(goal1);
        scope.Register(goal2);
        scope.Register(session);

        scope.GetAll(ObjectType.Goal).Should().HaveCount(2);
        scope.GetAll(ObjectType.Session).Should().HaveCount(1);
        scope.GetAll(ObjectType.Agent).Should().BeEmpty();

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task GetAll_Generic_按CLR类型过滤() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = SessionRouter.GetOrCreateScope(sessionId);
        await using var goal1 = new Goal("目标1");
        await using var goal2 = new Goal("目标2");

        scope.Register(goal1);
        scope.Register(goal2);

        var goals = scope.GetAll<Goal>();
        goals.Should().HaveCount(2);
        goals.Should().Contain(goal1);
        goals.Should().Contain(goal2);

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task Contains_判断是否存在() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = SessionRouter.GetOrCreateScope(sessionId);
        await using var goal = new Goal("测试目标");

        scope.Register(goal);
        scope.Contains(goal.ObjectId).Should().BeTrue();
        scope.Unregister(goal.ObjectId);
        scope.Contains(goal.ObjectId).Should().BeFalse();

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task Dispose_清理所有Entity() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = new SessionScope(sessionId);
        await using var goal1 = new Goal("目标1");
        await using var goal2 = new Goal("目标2");

        scope.Register(goal1);
        scope.Register(goal2);
        scope.Count.Should().Be(2);
        await scope.DisposeAsync();

        scope.IsDisposed.Should().BeTrue();
        scope.Count.Should().Be(0);
        goal1.LifecycleState.Should().Be(EntityLifecycle.Disposed);
        goal2.LifecycleState.Should().Be(EntityLifecycle.Disposed);

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task Register_已释放_抛ObjectDisposedException() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = new SessionScope(sessionId);
        await scope.DisposeAsync();

        var act = () => scope.Register(new Goal("测试"));
        act.Should().Throw<ObjectDisposedException>();

        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task Cache_只保留ObjectId索引且替换与释放后不残留旧实体() {
        var sessionId = new ObjectId(ObjectType.Session);
        var scope = new SessionScope(sessionId);

        await scope.Cache.SetAsync("cache-key", 1);
        var first = EntityResolver.GetAll<CacheEntryEntity<int>>().Single(e => e.CacheKey == "cache-key");
        var firstId = first.ObjectId;
        scope.Cache.Get<int>("cache-key").Should().Be(1);
        scope.Cache.Contains("cache-key").Should().BeTrue();

        await scope.Cache.SetAsync("cache-key", 2);

        EntityResolver.IsRegistered(firstId).Should().BeFalse();
        scope.Cache.Get<int>("cache-key").Should().Be(2);
        scope.Cache.Count.Should().Be(1);

        await scope.DisposeAsync();
        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task GetOrCreateScope_空SessionId_抛ArgumentException() {
        var act = () => SessionRouter.GetOrCreateScope(ObjectId.Empty);
        act.Should().Throw<ArgumentException>();

        await SessionRouter.ClearAsync();
    }
}