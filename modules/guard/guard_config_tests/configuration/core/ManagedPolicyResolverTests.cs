namespace Guard.Config.Tests.Config;

/// <summary>
/// TASK407 第 32 项 — 企业托管设置投影（managed-settings customHeadersHelper / lockedEffortLevel）。
/// 锁的是「只在 policy 快照生效 + 开关族门控 + 非法值降级」三条契约。
/// </summary>
public sealed class ManagedPolicyResolverTests {
    [Fact]
    public void Apply_MasterOff_LeavesConfigUntouched() {
        using var _ = new EnvScope(("JCC_MANAGED_POLICY_SETTINGS", "0"),
            ("JCC_MANAGED_CUSTOM_HEADERS", "1"), ("JCC_MANAGED_LOCKED_EFFORT", "1"));
        var policy = Policy("echo headers", "high");
        var config = new WorkflowConfig();

        var result = ManagedPolicyResolver.Apply(config, policy);

        result.Provider.CustomHeadersHelper.Should().BeNull("总开关关闭时不读取托管策略");
        result.LockedEffortLevel.Should().BeNull();
    }

    [Fact]
    public void Apply_MasterAndChildrenOn_ProjectsBothFields() {
        using var _ = new EnvScope(("JCC_MANAGED_POLICY_SETTINGS", "1"),
            ("JCC_MANAGED_CUSTOM_HEADERS", "1"), ("JCC_MANAGED_LOCKED_EFFORT", "1"));
        var policy = Policy("  /opt/acme/headers.sh  ", "xhigh");

        var result = ManagedPolicyResolver.Apply(new WorkflowConfig(), policy);

        result.Provider.CustomHeadersHelper.Should().Be("/opt/acme/headers.sh");
        result.LockedEffortLevel.Should().Be("max", "xhigh 别名归一为 max");
    }

    [Fact]
    public void Apply_ChildrenOff_ProjectsNothing() {
        using var _ = new EnvScope(("JCC_MANAGED_POLICY_SETTINGS", "1"),
            ("JCC_MANAGED_CUSTOM_HEADERS", "0"), ("JCC_MANAGED_LOCKED_EFFORT", "0"));
        var policy = Policy("echo headers", "low");

        var result = ManagedPolicyResolver.Apply(new WorkflowConfig(), policy);

        result.Provider.CustomHeadersHelper.Should().BeNull("子开关关闭只关闭该能力");
        result.LockedEffortLevel.Should().BeNull();
    }

    [Fact]
    public void Apply_OnlyHeadersChildOff_LockedEffortStillProjects() {
        using var _ = new EnvScope(("JCC_MANAGED_POLICY_SETTINGS", "1"),
            ("JCC_MANAGED_CUSTOM_HEADERS", "0"), ("JCC_MANAGED_LOCKED_EFFORT", "1"));
        var policy = Policy("echo headers", "medium");

        var result = ManagedPolicyResolver.Apply(new WorkflowConfig(), policy);

        result.Provider.CustomHeadersHelper.Should().BeNull();
        result.LockedEffortLevel.Should().Be("medium");
    }

    [Fact]
    public void Apply_InvalidEffort_IsIgnored() {
        using var _ = new EnvScope(("JCC_MANAGED_POLICY_SETTINGS", "1"),
            ("JCC_MANAGED_CUSTOM_HEADERS", "1"), ("JCC_MANAGED_LOCKED_EFFORT", "1"));

        var result = ManagedPolicyResolver.Apply(new WorkflowConfig(), Policy("echo h", "bogus"));

        result.LockedEffortLevel.Should().BeNull("非法 lockedEffortLevel 不能把会话锁到无效值");
        result.Provider.CustomHeadersHelper.Should().Be("echo h");
    }

    [Fact]
    public void Apply_NoPolicySnapshot_IgnoresMergedUserConfig() {
        using var _ = new EnvScope(("JCC_MANAGED_POLICY_SETTINGS", "1"),
            ("JCC_MANAGED_CUSTOM_HEADERS", "1"), ("JCC_MANAGED_LOCKED_EFFORT", "1"));

        var result = ManagedPolicyResolver.Apply(new WorkflowConfig(), policySettings: null);

        result.Provider.CustomHeadersHelper.Should().BeNull("用户/项目来源写这两个键不生效");
        result.LockedEffortLevel.Should().BeNull();
    }

    private static SettingsJson Policy(string helper, string lockedEffort)
        => new() { Current = new CurrentSettings { CustomHeadersHelper = helper, LockedEffortLevel = lockedEffort } };

    private sealed class EnvScope : IDisposable {
        private readonly List<(string Name, string? Old)> _previous = [];

        public EnvScope(params (string Name, string Value)[] values) {
            foreach (var (name, value) in values) {
                _previous.Add((name, Environment.GetEnvironmentVariable(name)));
                Environment.SetEnvironmentVariable(name, value);
            }
        }

        private int _disposed;

        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
            foreach (var (name, old) in _previous) {
                Environment.SetEnvironmentVariable(name, old);
            }
        }
    }
}
