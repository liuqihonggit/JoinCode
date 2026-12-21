namespace Composition.Tests.DependencyInjection;

/// <summary>
/// preprocess 洋葱链的 Profile 切换重建回归测试：首次解析后切换 Profile，后续分析/准备必须走新链。
/// </summary>
public sealed class ChatPreprocessorProfileRebuildTests {
    [Fact]
    public async Task ProfileSwitching_RebuildsAnalyzeAndPrepareChains() {
        var log = new List<string>();
        var profileA = MakeProfile("a", "a");
        var profileB = MakeProfile("b", "b");
        var profileManager = new FakeProfileManager(profileA, [profileA, profileB]);
        var factories = new Dictionary<string, Func<IServiceProvider, object>>(StringComparer.Ordinal) {
            ["preprocess-analyze-pipeline:analyze-a"] = _ => new RecordingMiddleware("analyze-a", log),
            ["preprocess-prepare-pipeline:prepare-a"] = _ => new RecordingMiddleware("prepare-a", log),
            ["preprocess-analyze-pipeline:analyze-b"] = _ => new RecordingMiddleware("analyze-b", log),
            ["preprocess-prepare-pipeline:prepare-b"] = _ => new RecordingMiddleware("prepare-b", log),
        };
        var services = new ServiceCollection();
        services.AddSingleton<IProfileManager>(profileManager);
        services.AddSingleton<ISystemReminderManager>(new Mock<ISystemReminderManager>().Object);
        services.AddSingleton<IChatContextManager>(new Mock<IChatContextManager>().Object);
        services.AddSingleton(JoinCode.Composition.NodeRegistry.NodeServiceResolver.Build(factories));
        services.AddSingleton<INodeRegistry>(sp => JoinCode.Composition.NodeRegistry.NodeRegistry.Build(sp));
        await using var provider = services.BuildServiceProvider();

        var preprocessor = BrainParts.CreateDeferredChatPreprocessor(provider);
        await preprocessor.AnalyzeAndInjectAsync("first", CancellationToken.None);
        await preprocessor.PrepareContextAsync("first", isDryRun: true);
        log.Should().Equal("analyze-a", "prepare-a");

        await profileManager.SwitchAsync("b");

        await preprocessor.AnalyzeAndInjectAsync("second", CancellationToken.None);
        await preprocessor.PrepareContextAsync("second", isDryRun: true);
        log.Should().Equal("analyze-a", "prepare-a", "analyze-b", "prepare-b");
    }

    [Fact]
    public async Task EnabledWhenFeatureFlag_OnNode_IsCountedByDeclaredAndPipelineRuns() {
        var log = new List<string>();
        var profile = MakeFlagProfile(enabledFlag: "flag-on");
        var factories = new Dictionary<string, Func<IServiceProvider, object>>(StringComparer.Ordinal) {
            ["preprocess-analyze-pipeline:flagged"] = _ => new RecordingMiddleware("flagged", log),
        };
        var services = new ServiceCollection();
        services.AddSingleton<IProfileManager>(new FakeProfileManager(profile, [profile]));
        services.AddSingleton<ISystemReminderManager>(new Mock<ISystemReminderManager>().Object);
        services.AddSingleton<IChatContextManager>(new Mock<IChatContextManager>().Object);
        services.AddSingleton<IFeatureFlagService>(new FakeFeatureFlagService(new Dictionary<string, bool> { ["flag-on"] = true }));
        services.AddSingleton(JoinCode.Composition.NodeRegistry.NodeServiceResolver.Build(factories));
        services.AddSingleton<INodeRegistry>(sp => JoinCode.Composition.NodeRegistry.NodeRegistry.Build(sp));
        await using var provider = services.BuildServiceProvider();

        var preprocessor = BrainParts.CreateDeferredChatPreprocessor(provider);
        await preprocessor.AnalyzeAndInjectAsync("first", CancellationToken.None);
        await preprocessor.PrepareContextAsync("first", isDryRun: true);

        log.Should().Equal("flagged");
    }

    [Fact]
    public async Task EnabledWhenFeatureFlag_OffOrServiceMissing_IsSkippedAndNotCounted() {
        foreach (var registerService in new[] { true, false }) {
            var log = new List<string>();
            var profile = MakeFlagProfile(enabledFlag: "flag-off");
            var factories = new Dictionary<string, Func<IServiceProvider, object>>(StringComparer.Ordinal) {
                ["preprocess-analyze-pipeline:flagged"] = _ => new RecordingMiddleware("flagged", log),
            };
            var services = new ServiceCollection();
            services.AddSingleton<IProfileManager>(new FakeProfileManager(profile, [profile]));
            services.AddSingleton<ISystemReminderManager>(new Mock<ISystemReminderManager>().Object);
            services.AddSingleton<IChatContextManager>(new Mock<IChatContextManager>().Object);
            if (registerService)
                services.AddSingleton<IFeatureFlagService>(new FakeFeatureFlagService(new Dictionary<string, bool> { ["flag-off"] = false }));
            services.AddSingleton(JoinCode.Composition.NodeRegistry.NodeServiceResolver.Build(factories));
            services.AddSingleton<INodeRegistry>(sp => JoinCode.Composition.NodeRegistry.NodeRegistry.Build(sp));
            await using var provider = services.BuildServiceProvider();

            var preprocessor = BrainParts.CreateDeferredChatPreprocessor(provider);
            await preprocessor.AnalyzeAndInjectAsync("first", CancellationToken.None);
            await preprocessor.PrepareContextAsync("first", isDryRun: true);

            log.Should().BeEmpty("开关关闭或服务缺失时节点由 registry fail-closed 跳过，计数同源为 0 不误报缺失");
        }
    }

    [Fact]
    public async Task EnabledWhenFeatureFlag_EnabledButMissingFactory_FailsFastInsteadOfSkipped() {
        var profile = MakeFlagProfile(enabledFlag: "flag-on");
        var factories = new Dictionary<string, Func<IServiceProvider, object>>(StringComparer.Ordinal);
        var services = new ServiceCollection();
        services.AddSingleton<IProfileManager>(new FakeProfileManager(profile, [profile]));
        services.AddSingleton<ISystemReminderManager>(new Mock<ISystemReminderManager>().Object);
        services.AddSingleton<IChatContextManager>(new Mock<IChatContextManager>().Object);
        services.AddSingleton<IFeatureFlagService>(new FakeFeatureFlagService(new Dictionary<string, bool> { ["flag-on"] = true }));
        services.AddSingleton(JoinCode.Composition.NodeRegistry.NodeServiceResolver.Build(factories));
        services.AddSingleton<INodeRegistry>(sp => JoinCode.Composition.NodeRegistry.NodeRegistry.Build(sp));
        await using var provider = services.BuildServiceProvider();

        var preprocessor = BrainParts.CreateDeferredChatPreprocessor(provider);
        var act = () => preprocessor.AnalyzeAndInjectAsync("first", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*节点装配失败*node='flagged'*");
    }

    private static ResolvedProfile MakeFlagProfile(string enabledFlag) {
        var empty = FrozenDictionary<string, string>.Empty;
        var consumers = new Dictionary<string, ResolvedConsumerConfig>(StringComparer.Ordinal) {
            ["preprocess-analyze-pipeline"] = new(
                "preprocess-analyze-pipeline",
                [new ResolvedNodeEntry("flagged", 100, enabledFlag, empty)]),
            ["preprocess-prepare-pipeline"] = new(
                "preprocess-prepare-pipeline",
                []),
        };
        return new ResolvedProfile("flagged", consumers.ToFrozenDictionary(StringComparer.Ordinal));
    }

    private sealed class FakeFeatureFlagService(IReadOnlyDictionary<string, bool> values) : IFeatureFlagService {
        public Task<bool> IsEnabledAsync(string featureKey, Dictionary<string, string>? attributes = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(values.TryGetValue(featureKey, out var enabled) && enabled);

        public Task<T?> GetVariantAsync<T>(string featureKey, T? defaultValue = default, Dictionary<string, string>? attributes = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(defaultValue);

        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyDictionary<string, JoinCode.Abstractions.Models.Features.FeatureFlag>> GetAllFlagsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, JoinCode.Abstractions.Models.Features.FeatureFlag>>(new Dictionary<string, JoinCode.Abstractions.Models.Features.FeatureFlag>());
    }

    private static ResolvedProfile MakeProfile(string profileName, string suffix) {
        var empty = FrozenDictionary<string, string>.Empty;
        var consumers = new Dictionary<string, ResolvedConsumerConfig>(StringComparer.Ordinal) {
            ["preprocess-analyze-pipeline"] = new(
                "preprocess-analyze-pipeline",
                [new ResolvedNodeEntry("analyze-" + suffix, 100, null, empty)]),
            ["preprocess-prepare-pipeline"] = new(
                "preprocess-prepare-pipeline",
                [new ResolvedNodeEntry("prepare-" + suffix, 100, null, empty)]),
        };
        return new ResolvedProfile(profileName, consumers.ToFrozenDictionary(StringComparer.Ordinal));
    }

    private sealed class RecordingMiddleware(string name, List<string> log) : IMiddleware<PreprocessContext> {
        public Task InvokeAsync(PreprocessContext context, MiddlewareDelegate<PreprocessContext> next, CancellationToken ct) {
            log.Add(name);
            return next(context, ct);
        }
    }

    private sealed class FakeProfileManager : IProfileManager {
        private readonly Dictionary<string, ResolvedProfile> _profiles;
        private Func<ResolvedProfile, ResolvedProfile, ValueTask>? _handlers;

        public FakeProfileManager(ResolvedProfile initial, IEnumerable<ResolvedProfile> all) {
            Current = initial;
            _profiles = all.ToDictionary(profile => profile.Name, StringComparer.Ordinal);
        }

        public ResolvedProfile Current { get; private set; }

        public IReadOnlyList<string> AvailableProfiles => _profiles.Keys.ToList();

        public event Func<ResolvedProfile, ResolvedProfile, ValueTask>? ProfileSwitching {
            add => _handlers += value;
            remove => _handlers -= value;
        }

        public async Task SwitchAsync(string profileName, CancellationToken cancellationToken = default) {
            var target = _profiles[profileName];
            if (_handlers is not null) {
                var old = Current;
                foreach (var handler in _handlers.GetInvocationList()) {
                    await ((Func<ResolvedProfile, ResolvedProfile, ValueTask>)handler)(old, target);
                }
            }
            Current = target;
        }
    }
}