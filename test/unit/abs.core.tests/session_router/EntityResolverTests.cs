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
        await SessionRouter.ClearAsync();
    }
}
