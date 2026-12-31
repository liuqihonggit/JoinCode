namespace Abs.Tests.SessionRouterTests;

[Collection(nameof(SessionRouterCollection))]
public sealed class EntityResolverTests {
    public EntityResolverTests() {
        _ = SessionRouter.ClearAsync();
    }

    private sealed class ResolverTestEntity : Entity {
        public ResolverTestEntity(ObjectId sessionId = default, bool registerToSessionRouter = true)
            : base(ObjectType.Agent, sessionId, "resolver-test", registerToSessionRouter) { }
    }

    [Fact]
    public async Task Register_按ObjectId可解析全局与会话实体() {
        var sessionId = new ObjectId(ObjectType.Session);
        await using var entity = new ResolverTestEntity(sessionId);

        EntityResolver.Resolve<ResolverTestEntity>(entity.ObjectId).Should().BeSameAs(entity);
        EntityResolver.ResolveInSession<ResolverTestEntity>(sessionId, entity.ObjectId).Should().BeSameAs(entity);
        EntityResolver.ResolveEntity(entity.ObjectId).Should().BeSameAs(entity);
        EntityResolver.Resolve<WorktreeEntity>(entity.ObjectId).Should().BeNull();
        EntityResolver.TryResolve<ResolverTestEntity>(entity.ObjectId, out var resolved).Should().BeTrue();
        resolved.Should().BeSameAs(entity);
    }

    [Fact]
    public async Task Register_跳过会话注册时仅全局可见() {
        var sessionId = new ObjectId(ObjectType.Session);
        await using var entity = new ResolverTestEntity(sessionId, registerToSessionRouter: false);

        EntityResolver.Resolve<ResolverTestEntity>(entity.ObjectId).Should().BeSameAs(entity);
        EntityResolver.ResolveInSession<ResolverTestEntity>(sessionId, entity.ObjectId).Should().BeNull();
        EntityResolver.TryResolveInSession<ResolverTestEntity>(sessionId, entity.ObjectId, out _).Should().BeFalse();
    }

    [Fact]
    public async Task Dispose_同时注销全局与会话解析() {
        var sessionId = new ObjectId(ObjectType.Session);
        var entity = new ResolverTestEntity(sessionId); // not-owning: 测试中手动释放以验证注销
        var id = entity.ObjectId;

        await entity.DisposeAsync();

        EntityResolver.Resolve<ResolverTestEntity>(id).Should().BeNull();
        EntityResolver.ResolveEntity(id).Should().BeNull();
        EntityResolver.ResolveInSession<ResolverTestEntity>(sessionId, id).Should().BeNull();
        SessionRouter.TryGetScope(sessionId, out var scope).Should().BeTrue();
        scope!.Value.Count.Should().Be(0);
        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task FileContentEntity_按ObjectId解析统一持有路径MIME扩展名与大小() {
        var sessionId = new ObjectId(ObjectType.Session);
        await using var record = new FileContentEntity(
            FilePath.From("/tmp/mcp-output/result.png"),
            ByteSize.FromBytes(12),
            MimeType.From("image/png"),
            FileExtension.From("png"),
            sessionId: sessionId);

        EntityResolver.Resolve<FileContentEntity>(record.ObjectId).Should().BeSameAs(record);
        record.FilePath.Value.Should().EndWith("result.png");
        record.MimeType?.Value.Should().Be("image/png");
        record.Extension?.Value.Should().Be("png");
        record.Size.Value.Should().Be(12);
    }

    [Fact]
    public async Task GetAll_按运行时类型返回实体并在释放后移除() {
        var sessionId = new ObjectId(ObjectType.Session);
        var entity = new ResolverTestEntity(sessionId);

        EntityResolver.GetAll<ResolverTestEntity>().Should().Contain(entity);
        EntityResolver.GetAll<Entity>().Should().Contain(entity);
        EntityResolver.Count.Should().BeGreaterThan(0);

        await entity.DisposeAsync();

        EntityResolver.GetAll<ResolverTestEntity>().Should().NotContain(entity);
        EntityResolver.GetAll<Entity>().Should().NotContain(entity);
        await SessionRouter.ClearAsync();
    }

    [Fact]
    public void ObjectIdManager_重复注册不同实例快速失败且实例安全注销() {
        var id = new ObjectId(ObjectType.Agent, "identity-map-test");
        var first = new object();
        var second = new object();
        try {
            ObjectIdManager.Register(first, id);
            ObjectIdManager.Register(first, id);
            var act = () => ObjectIdManager.Register(second, id);
            act.Should().Throw<InvalidOperationException>();
            ObjectIdManager.Unregister(id, second).Should().BeFalse();
            ObjectIdManager.IsRegistered(id).Should().BeTrue();
            ObjectIdManager.Unregister(id, first).Should().BeTrue();
            ObjectIdManager.IsRegistered(id).Should().BeFalse();
        } finally {
            ObjectIdManager.Unregister(id);
        }
    }

    [Fact]
    public async Task 无显式会话实体作为自会话根且释放后不残留作用域() {
        var baselineScopes = SessionRouter.ScopeCount;
        var baselineCount = EntityResolver.Count;
        var entities = Enumerable.Range(0, 64).Select(_ => new ResolverTestEntity()).ToList();
        try {
            entities.Should().OnlyContain(e => e.SessionId == e.ObjectId);
            SessionRouter.ScopeCount.Should().Be(baselineScopes + entities.Count);
            EntityResolver.Count.Should().Be(baselineCount + entities.Count);
            foreach (var entity in entities)
                EntityResolver.ResolveInSession<ResolverTestEntity>(entity.ObjectId, entity.ObjectId).Should().BeSameAs(entity);

            foreach (var entity in entities)
                await entity.DisposeAsync();

            EntityResolver.Count.Should().Be(baselineCount);
            entities.Should().OnlyContain(e => !EntityResolver.IsRegistered(e.ObjectId));
            SessionRouter.ScopeCount.Should().Be(baselineScopes);
            SessionRouter.TryGetScope(entities[0].ObjectId, out _).Should().BeFalse();
        } finally {
            foreach (var entity in entities)
                await entity.DisposeAsync();
        }
    }

    [Fact]
    public async Task SessionContext_显式上下文仍创建会话作用域并按会话隔离解析() {
        var sessionId = new ObjectId(ObjectType.Session);
        var baselineScopes = SessionRouter.ScopeCount;
        using (SessionContext.EnterScope(sessionId)) {
            await using var entity = new ResolverTestEntity();

            entity.SessionId.Should().Be(sessionId);
            SessionRouter.ScopeCount.Should().Be(baselineScopes + 1);
            EntityResolver.ResolveInSession<ResolverTestEntity>(sessionId, entity.ObjectId).Should().BeSameAs(entity);
        }
        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task GetTypeCounts_随实体注册与释放同步更新() {
        var sessionId = new ObjectId(ObjectType.Session);
        var baseline = EntityResolver.GetTypeCounts().GetValueOrDefault(ObjectType.Goal);
        var goal = new Goal("type-count-test", sessionId: sessionId);

        EntityResolver.GetTypeCounts().GetValueOrDefault(ObjectType.Goal).Should().Be(baseline + 1);

        await goal.DisposeAsync();

        EntityResolver.GetTypeCounts().GetValueOrDefault(ObjectType.Goal).Should().Be(baseline);
        await SessionRouter.ClearAsync();
    }

    [Fact]
    public async Task 专用Registry视图_随实体释放自动更新而不重复保存映射() {
        var sessionId = new ObjectId(ObjectType.Session);
        var goal = new Goal("registry-view-test", sessionId: sessionId);

        Goal.Registry.GetPursuing().Should().Contain(goal);
        Goal.Registry.Get(goal.ObjectId).Should().BeSameAs(goal);
        Goal.Registry.Count.Should().BeGreaterThan(0);

        await goal.DisposeAsync();

        Goal.Registry.GetPursuing().Should().NotContain(goal);
        Goal.Registry.Get(goal.ObjectId).Should().BeNull();
        await SessionRouter.ClearAsync();
    }
}
