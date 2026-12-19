namespace Core.Security.Sandbox;

/// <summary>
/// 沙箱提供器降级链 — <see cref="SandboxManager"/> 与 <see cref="SandboxLifecycleActor"/> 共用同一份
/// profile 降级顺序，禁止各入口自行硬编码 Soft/Process 顺序。
/// </summary>
internal static class SandboxProviderFallback {
    internal static (ISandboxProvider Provider, SandboxType RequestedType, bool FallbackUsed) Resolve(
        ImmutableHamT<SandboxType, ISandboxProvider> providers,
        SandboxType requestedType,
        IReadOnlyList<SandboxType> fallbackOrder,
        ILogger? logger,
        string source) {
        var type = requestedType;
        if (type == SandboxType.None) {
            var envType = Environment.GetEnvironmentVariable(JccEnvVar.SandboxMode.ToValue());
            if (!string.IsNullOrEmpty(envType)
                && SandboxTypeExtensions.FromValue(envType) is { } parsed
                && parsed != SandboxType.None) {
                type = parsed;
            }

            if (type == SandboxType.None) {
                type = SandboxType.Soft;
            }
        }

        if (providers.TryGetValue(type, out var provider)) {
            return (provider, type, false);
        }

        var attempts = new List<string> { type.ToValue() };
        foreach (var fallbackType in fallbackOrder) {
            if (fallbackType == type) continue;
            attempts.Add(fallbackType.ToValue());
            if (providers.TryGetValue(fallbackType, out var fallbackProvider)) {
                logger?.LogWarning(
                    "[SANDBOX-CHAIN] {Source} 请求 {Requested} 不可用，按 profile 顺序降级到 {Actual}; 尝试顺序: {Attempts}",
                    source, type.ToValue(), fallbackType.ToValue(), string.Join(" > ", attempts));
                return (fallbackProvider, type, true);
            }
        }

        var available = string.Join(", ", providers.Keys.Select(static k => k.ToValue()));
        logger?.LogWarning(
            "[SANDBOX-CHAIN] {Source} 请求 {Requested} 不可用且无降级选项; 尝试顺序: {Attempts}; 可用: {Available}",
            source, type.ToValue(), string.Join(" > ", attempts), available);
        throw new InvalidOperationException(
            $"[GRD009] 沙箱类型 '{type.ToValue()}' 不可用且无降级选项。降级顺序: {string.Join(" > ", fallbackOrder.Select(static t => t.ToValue()))}；可用类型: {available}");
    }
}