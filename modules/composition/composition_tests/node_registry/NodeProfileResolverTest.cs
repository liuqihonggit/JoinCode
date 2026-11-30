namespace JoinCode.Composition.NodeRegistry.Tests;

/// <summary>
/// NodeProfileResolver 单元测试 — 验证 Profile 继承链解析（排除/新增/覆写）
/// </summary>
public sealed class NodeProfileResolverTest {
    [Fact]
    public void Resolve_NoInherits_ReturnsSelfConsumers() {
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("chat-pipeline", MakeNode("node-a", 100), MakeNode("node-b", 200))
        ));
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile));

        var resolved = resolver.Resolve("base");

        resolved.Name.Should().Be("base");
        resolved.Consumers.Should().ContainKey("chat-pipeline");
        resolved.Consumers["chat-pipeline"].Nodes.Should().HaveCount(2);
    }

    [Fact]
    public void Resolve_WithInherits_MergesParentConsumers() {
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("chat-pipeline", MakeNode("node-a", 100))
        ));
        var childProfile = MakeProfile("child", inherits: "base");
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        resolved.Consumers.Should().ContainKey("chat-pipeline");
        resolved.Consumers["chat-pipeline"].Nodes.Should().HaveCount(1);
        resolved.Consumers["chat-pipeline"].Nodes[0].Id.Should().Be("node-a");
    }

    [Fact]
    public void Resolve_Excludes_RemovesNodeFromAllConsumers() {
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("pipeline-a", MakeNode("crash-snapshot-mw", 50), MakeNode("node-a", 100)),
            MakeConsumer("pipeline-b", MakeNode("crash-snapshot-mw", 50), MakeNode("node-b", 100))
        ));
        var childProfile = MakeProfile("child", inherits: "base", excludes: ["crash-snapshot-mw"]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        resolved.Consumers["pipeline-a"].Nodes.Should().NotContain(n => n.Id == "crash-snapshot-mw");
        resolved.Consumers["pipeline-b"].Nodes.Should().NotContain(n => n.Id == "crash-snapshot-mw");
        resolved.Consumers["pipeline-a"].Nodes.Should().Contain(n => n.Id == "node-a");
        resolved.Consumers["pipeline-b"].Nodes.Should().Contain(n => n.Id == "node-b");
    }

    [Fact]
    public void Resolve_ScopedExclude_RemovesNodeFromOneConsumerOnly() {
        // TASK100 S7：`consumer:node` 只影响指定消费点 —— 这是「工具组 web」与「将来的 web 中间件」
        // 互不误伤的唯一保证。两个消费点里故意放同一个节点 ID，验证作用域真的生效。
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("web-pipeline", MakeNode("web", 100), MakeNode("web-fetch-mw", 200)),
            MakeConsumer("tool-groups", MakeNode("web", 100), MakeNode("file", 200))
        ));
        var childProfile = MakeProfile("child", inherits: "base", excludes: ["tool-groups:web"]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        resolved.Consumers["tool-groups"].Nodes.Should().NotContain(n => n.Id == "web");
        resolved.Consumers["tool-groups"].Nodes.Should().Contain(n => n.Id == "file");
        resolved.Consumers["web-pipeline"].Nodes.Should().Contain(n => n.Id == "web", "限定写法不得波及同名节点所在的其它消费点");
        resolved.Consumers["web-pipeline"].Nodes.Should().Contain(n => n.Id == "web-fetch-mw");
    }

    [Fact]
    public void Resolve_ScopedExcludeWithUnknownPrefix_TreatedAsPlainNodeId() {
        // 冒号不是「一定是限定符」：前缀不是已存在的消费点时，整串按节点 ID 处理。
        // 这样写错消费点名只会「什么都没排掉」，不会把某个真实节点悄悄删掉。
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("pipeline-a", MakeNode("node-a", 100), MakeNode("node-b", 200))
        ));
        var childProfile = MakeProfile("child", inherits: "base", excludes: ["typo-consumer:node-a"]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        resolved.Consumers["pipeline-a"].Nodes.Should().HaveCount(2);
        resolved.Consumers["pipeline-a"].Nodes.Should().Contain(n => n.Id == "node-a");
    }

    [Fact]
    public void Resolve_Includes_AddsNodesToExistingConsumer() {
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("tool-dispatch", MakeNode("shell", 0))
        ));
        var childProfile = MakeProfile("child", inherits: "base", includes: MakeConsumers(
            MakeConsumer("tool-dispatch", MakeNode("sdk-api-tool", 0))
        ));
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        resolved.Consumers["tool-dispatch"].Nodes.Should().HaveCount(2);
        resolved.Consumers["tool-dispatch"].Nodes.Should().Contain(n => n.Id == "shell");
        resolved.Consumers["tool-dispatch"].Nodes.Should().Contain(n => n.Id == "sdk-api-tool");
    }

    [Fact]
    public void Resolve_Includes_CreatesNewConsumer() {
        var baseProfile = MakeProfile("base");
        var childProfile = MakeProfile("child", inherits: "base", includes: MakeConsumers(
            MakeConsumer("new-consumer", MakeNode("new-node", 0))
        ));
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        resolved.Consumers.Should().ContainKey("new-consumer");
        resolved.Consumers["new-consumer"].Nodes.Should().HaveCount(1);
        resolved.Consumers["new-consumer"].Nodes[0].Id.Should().Be("new-node");
    }

    [Fact]
    public void Resolve_Overrides_ModifiesNodeConfig() {
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("shell-pipeline",
                MakeNode("shell-timeout-keyword-mw", 100, config: MakeConfig("timeout", "60")))
        ));
        var childProfile = MakeProfile("child", inherits: "base", overrides: [
            new NodeProfileOverride("shell-pipeline", "shell-timeout-keyword-mw", null, MakeConfig("timeout", "600"))
        ]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        var node = resolved.Consumers["shell-pipeline"].Nodes
            .Should().ContainSingle(n => n.Id == "shell-timeout-keyword-mw").Subject;
        node.Config["timeout"].Should().Be("600");
    }

    [Fact]
    public void Resolve_Overrides_ModifiesNodePriority() {
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("pipeline-a", MakeNode("node-a", 100))
        ));
        var childProfile = MakeProfile("child", inherits: "base", overrides: [
            new NodeProfileOverride("pipeline-a", "node-a", 500, null)
        ]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");

        resolved.Consumers["pipeline-a"].Nodes[0].Priority.Should().Be(500);
    }

    [Fact]
    public void Resolve_MultiLevelInheritance_ChainsCorrectly() {
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("pipeline-a",
                MakeNode("node-a", 100), MakeNode("node-b", 200), MakeNode("node-c", 300))
        ));
        var middleProfile = MakeProfile("middle", inherits: "base", excludes: ["node-b"]);
        var leafProfile = MakeProfile("leaf", inherits: "middle", excludes: ["node-c"]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, middleProfile, leafProfile));

        var resolved = resolver.Resolve("leaf");

        resolved.Name.Should().Be("leaf");
        resolved.Consumers["pipeline-a"].Nodes.Should().HaveCount(1);
        resolved.Consumers["pipeline-a"].Nodes[0].Id.Should().Be("node-a");
    }

    [Fact]
    public void Resolve_NonExistentProfile_Throws() {
        var resolver = new NodeProfileResolver(new Dictionary<string, NodeProfile>().ToFrozenDictionary());

        var act = () => resolver.Resolve("non-existent");
        act.Should().Throw<ArgumentException>();
    }

    // ===== G4 metadata 配置注入（复用 profile config 的保留命名空间，自动获得继承能力）=====

    [Fact]
    public void NodeMetadata_FromConfig_ParsesReservedKeys() {
        var config = new Dictionary<string, string> {
            ["max-requests"] = "30",                                        // 业务 config 不干扰
            [NodeMetadata.ConfigPrefix + "version"] = "2.1.0",
            [NodeMetadata.ConfigPrefix + "dependencies"] = "config-key-registry,feature-flag",
            [NodeMetadata.ConfigPrefix + "capabilities"] = "rate-limit,audit",
            [NodeMetadata.ConfigPrefix + "required-capabilities"] = "feature-flag",
            // priority / enabled-when 是路由字段，不放在 meta.* 里：由 NodeRegistry 从 ResolvedNodeEntry 填。
        }.ToFrozenDictionary();

        var meta = NodeMetadata.FromConfig(config);

        Assert.NotNull(meta);
        meta.Version.Should().Be("2.1.0");
        meta.Dependencies.Should().Equal("config-key-registry", "feature-flag");
        meta.Capabilities.Should().Equal("rate-limit", "audit");
        meta.RequiredCapabilities.Should().Equal("feature-flag");
        meta.Priority.Should().Be(0);                 // 自描述解析不碰路由字段
        meta.EnabledWhenFeatureFlag.Should().BeNull();
    }

    [Fact]
    public void NodeMetadata_FromConfig_NoReservedKeys_ReturnsNull() {
        var config = new Dictionary<string, string> { ["max-requests"] = "30" }.ToFrozenDictionary();

        NodeMetadata.FromConfig(config).Should().BeNull();
    }

    [Fact]
    public void NodeMetadata_FromConfig_AfterProfileInheritance_OverridesParent() {
        // metadata 搭 Profile 继承便车：子只覆写 version，capabilities 从父 config 继承。
        var baseProfile = MakeProfile("base", consumers: MakeConsumers(
            MakeConsumer("chat-pipeline", MakeNode("rate-limit-mw", 100,
                config: new Dictionary<string, string> {
                    [NodeMetadata.ConfigPrefix + "version"] = "1.0.0",
                    [NodeMetadata.ConfigPrefix + "capabilities"] = "rate-limit"
                }.ToFrozenDictionary()))
        ));
        var childProfile = MakeProfile("child", inherits: "base", overrides: [
            new NodeProfileOverride("chat-pipeline", "rate-limit-mw", null,
                new Dictionary<string, string> { [NodeMetadata.ConfigPrefix + "version"] = "2.1.0" }.ToFrozenDictionary())
        ]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile, childProfile));

        var resolved = resolver.Resolve("child");
        var meta = NodeMetadata.FromConfig(resolved.Consumers["chat-pipeline"].Nodes[0].Config);

        Assert.NotNull(meta);
        meta.Version.Should().Be("2.1.0");                  // 子覆写
        meta.Capabilities.Should().Equal("rate-limit");     // 父继承（子未提及）
    }

    /// <summary>
    /// 根 profile（无 inherits）也要应用 excludes。
    /// <para>此前 `ResolveSelf` 直接把 consumers 拷出来就返回，连 excludes 都不看 —— 于是
    /// <c>base.yaml</c> 里写的排除项**静默无效**（没有警告、没有报错，节点照旧存在）。
    /// 这个坑是在写「切到未声明协议」的探针时踩到的：给 base 加 `llm-providers:jev` 排除后
    /// 声明集合一点没变，只能改用直接删声明行绕开。</para>
    /// </summary>
    [Fact]
    public void Resolve_RootProfileWithExcludes_RemovesNode() {
        var baseProfile = MakeProfile(
            "base",
            consumers: MakeConsumers(
                MakeConsumer("pipeline-a", MakeNode("node-a", 100), MakeNode("node-b", 200))),
            excludes: ["pipeline-a:node-b"]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile));

        var resolved = resolver.Resolve("base");

        resolved.Consumers["pipeline-a"].Nodes.Should().NotContain(n => n.Id == "node-b");
        resolved.Consumers["pipeline-a"].Nodes.Should().Contain(n => n.Id == "node-a");
    }

    [Fact]
    public void Resolve_RootProfileWithUnscopedExclude_RemovesFromAllConsumers() {
        var baseProfile = MakeProfile(
            "base",
            consumers: MakeConsumers(
                MakeConsumer("pipeline-a", MakeNode("shared-mw", 50), MakeNode("node-a", 100)),
                MakeConsumer("pipeline-b", MakeNode("shared-mw", 50), MakeNode("node-b", 100))),
            excludes: ["shared-mw"]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile));

        var resolved = resolver.Resolve("base");

        resolved.Consumers["pipeline-a"].Nodes.Should().NotContain(n => n.Id == "shared-mw");
        resolved.Consumers["pipeline-b"].Nodes.Should().NotContain(n => n.Id == "shared-mw");
    }

    [Fact]
    public void Resolve_RootProfileExcludingMissingNode_DoesNotThrow() {
        var baseProfile = MakeProfile(
            "base",
            consumers: MakeConsumers(MakeConsumer("pipeline-a", MakeNode("node-a", 100))),
            excludes: ["no-such-node"]);
        var resolver = new NodeProfileResolver(MakeProfilesDict(baseProfile));

        var act = () => resolver.Resolve("base");

        act.Should().NotThrow("排除一个不存在的节点是配置错误，不该让整个装配起不来");
        resolver.Resolve("base").Consumers["pipeline-a"].Nodes.Should().HaveCount(1);
    }

    // === Helpers ===

    private static NodeProfile MakeProfile(
        string name,
        string? inherits = null,
        Dictionary<string, ConsumerConfig>? consumers = null,
        string[]? excludes = null,
        NodeProfileOverride[]? overrides = null,
        Dictionary<string, ConsumerConfig>? includes = null
    ) => new(
        Name: name,
        Inherits: inherits,
        Consumers: (consumers ?? new()).ToFrozenDictionary(),
        Excludes: excludes is null ? FrozenSet<string>.Empty : FrozenSet.Create(excludes),
        Overrides: overrides ?? [],
        Includes: (includes ?? new()).ToFrozenDictionary()
    );

    private static NodeEntryConfig MakeNode(string id, int priority, string? flag = null, FrozenDictionary<string, string>? config = null)
        => new(id, priority, flag, config ?? FrozenDictionary<string, string>.Empty);

    private static ConsumerConfig MakeConsumer(string id, params NodeEntryConfig[] nodes)
        => new(id, nodes);

    private static Dictionary<string, ConsumerConfig> MakeConsumers(params ConsumerConfig[] consumers)
        => consumers.ToDictionary(c => c.ConsumerId, c => c);

    private static FrozenDictionary<string, string> MakeConfig(string key, string value)
        => new Dictionary<string, string> { [key] = value }.ToFrozenDictionary();

    private static FrozenDictionary<string, NodeProfile> MakeProfilesDict(params NodeProfile[] profiles)
        => profiles.ToDictionary(p => p.Name).ToFrozenDictionary();
}
