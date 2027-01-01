namespace JoinCode.Composition.DependencyInjection.Tests;

/// <summary>
/// TASK407 第 32 项 — 企业托管 lockedEffortLevel 对执行设置提供者的锁定语义。
/// </summary>
public sealed class ManagedLockedEffortTests {
    [Fact]
    public async Task LockedConfig_OverridesPersistedAndIgnoresSetter() {
        await using var provider = CreateProvider(new WorkflowConfig { LockedEffortLevel = "high" });

        provider.LockedEffortLevel.Should().Be(EffortLevel.High);
        provider.EffortLevel.Should().Be(EffortLevel.High);

        provider.EffortLevel = EffortLevel.Low;

        provider.EffortLevel.Should().Be(EffortLevel.High, "锁定后 setter 不得改写请求侧读到的级别");
    }

    [Fact]
    public async Task UnlockedConfig_ReturnsNullAndAllowsSetter() {
        await using var provider = CreateProvider(new WorkflowConfig());

        provider.LockedEffortLevel.Should().BeNull();
        provider.EffortLevel = EffortLevel.Medium;
        provider.EffortLevel.Should().Be(EffortLevel.Medium);
    }

    private static ExecutionSettingsProvider CreateProvider(WorkflowConfig config) {
        var fs = new Mock<IFileSystem>();
        var registry = new Mock<IProviderDefinitionRegistry>();
        return new ExecutionSettingsProvider(config, fs.Object, registry.Object);
    }
}
