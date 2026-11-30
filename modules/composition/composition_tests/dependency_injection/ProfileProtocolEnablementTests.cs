namespace JoinCode.Composition.DependencyInjection.Tests;

/// <summary>
/// TASK151 §8.2 — 协议启用判定：与请求期同一份 profile 声明、同一套措辞。
/// <para>这组测试的价值在于「两处判据不会分叉」：如果这里自己解析节点名，
/// 请求期就该出现「切换放行、请求拒绝」，用户会以为是自己操作错了。</para>
/// </summary>
public sealed class ProfileProtocolEnablementTests {
    private const string ConsumerId = "llm-providers";

    [Fact]
    public async Task IsEnabled_DeclaredProtocol_ReturnsTrue() {
        await using var gate = Gate(("anthropic", 600));

        gate.IsEnabled(ProtocolKind.Anthropic).Should().BeTrue();
    }

    [Fact]
    public async Task IsEnabled_UndeclaredProtocol_ReturnsFalse() {
        await using var gate = Gate(("anthropic", 600));

        gate.IsEnabled(ProtocolKind.Jev).Should().BeFalse("jev 没在 profile 声明，请求期也会拒");
    }

    [Fact]
    public async Task TryDescribeDisabled_Undeclared_ReturnsConsumerLevelReason() {
        await using var gate = Gate(("anthropic", 600));

        gate.TryDescribeDisabled(ProtocolKind.Jev, out var reason).Should().BeTrue();

        reason.Should().Contain("LLM-PROVIDER-DISABLED", "文案要与请求期同一个错误码")
            .And.Contain(ConsumerId, "要指出是哪个消费点的声明")
            .And.Contain("base.yaml", "要给出处置方式");
    }

    [Fact]
    public async Task TryDescribeDisabled_Declared_ReturnsFalseWithEmptyReason() {
        await using var gate = Gate(("anthropic", 600));

        gate.TryDescribeDisabled(ProtocolKind.Anthropic, out var reason).Should().BeFalse();
        reason.Should().BeEmpty();
    }

    [Fact]
    public async Task IsEnabled_WithoutProfileManager_TreatsAllAsEnabled() {
        await using var gate = new ProfileProtocolEnablement();

        gate.IsEnabled(ProtocolKind.Jev).Should().BeTrue("未注入 profile 时与请求期的 AllEnabled 一致");
    }

    [Fact]
    public async Task IsEnabled_WhenConsumerMissing_TreatsAllAsEnabled() {
        await using var gate = new ProfileProtocolEnablement(new FakeProfileManager(Profile("base")));

        gate.IsEnabled(ProtocolKind.Jev).Should().BeTrue("profile 没声明这个消费点等于不限制");
    }

    [Fact]
    public async Task IsEnabled_WhenDeclarationIsBroken_FailsClosed() {
        await using var gate = new ProfileProtocolEnablement(
            new FakeProfileManager(ProfileWithRawIds("no-such-node")));

        gate.IsEnabled(ProtocolKind.Anthropic).Should().BeFalse("声明写错时拒绝切换，而不是放行到请求期才炸");
    }

    private static ProfileProtocolEnablement Gate(params (string Id, int Priority)[] nodes)
        => new(new FakeProfileManager(ProfileWithNodes(nodes)));

    private static ResolvedProfile Profile(string name, params string[] consumerIds) => new(
        name,
        consumerIds.ToFrozenDictionary(
            static id => id,
            static id => new ResolvedConsumerConfig(id, []),
            StringComparer.Ordinal));

    private static ResolvedProfile ProfileWithNodes(params (string Id, int Priority)[] nodes)
        => ProfileWithRawIds(nodes.Select(static n => n.Id).ToArray());

    private static ResolvedProfile ProfileWithRawIds(params string[] nodeIds) => new(
        "base",
        new Dictionary<string, ResolvedConsumerConfig>(StringComparer.Ordinal) {
            [ConsumerId] = new(
                ConsumerId,
                nodeIds.Select(static id => new ResolvedNodeEntry(id, 0, null, FrozenDictionary<string, string>.Empty)).ToArray()),
        }.ToFrozenDictionary(StringComparer.Ordinal));

    /// <summary>Profile 管理器替身 — 只提供 Current。</summary>
    private sealed class FakeProfileManager(ResolvedProfile current) : IProfileManager {
        public ResolvedProfile Current { get; } = current;
        public IReadOnlyList<string> AvailableProfiles => [Current.Name];

        public Task SwitchAsync(string profileName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public event Func<ResolvedProfile, ResolvedProfile, ValueTask>? ProfileSwitching { add { } remove { } }
    }
}
