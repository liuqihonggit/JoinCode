namespace Core.Query.Perception;

/// <summary>看门狗投影源 provider（ADR 0227）— 优先复用宿主级常驻监控，未注册时回退本地实例。</summary>
internal static class WatchdogPerceptionProvider {
    /// <summary>创建看门狗投影源（开关关闭/无服务容器返回空）。</summary>
    public static Task<IReadOnlyList<IPerceptionSource>> CreateAsync(
        PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.ToolWatchdogEnabled) return Task.FromResult<IReadOnlyList<IPerceptionSource>>([]);
        var services = request.ServiceProvider;
        var suspectAfter = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogSuspectMs");
        var escalateAfter = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogEscalateMs");
        var taskHost = services.GetService<IToolTaskHost>();
        var lockProbe = services.GetService<ILockWaitProbe>();
        var networkProbe = services.GetService<INetworkReconnectProbe>();
        var monitor = services.GetService<ToolTaskWatchdogMonitor>();
        var recovery = taskHost is null ? null : request.CreateWatchdogRecovery(taskHost);
        IPerceptionSource source = monitor is not null
            ? new ToolTaskWatchdogSource(monitor)
            : new ToolTaskWatchdogSource(
                taskHost, suspectAfter, escalateAfter,
                systemActuator: services.GetService<ISystemActuatorRegistry>(),
                mailbox: services.GetService<IAgentNotificationQueue>(),
                lockProbe: lockProbe,
                networkProbe: networkProbe,
                recovery: recovery);
        var recoveryWired = recovery is not null
            || (monitor is not null && taskHost is not null && JccFeatureFlags.ToolWatchdogAutoRecoveryEnabled);
        Diag.WriteLine($"[PERCEPTION] tool-task-watchdog wired suspect={suspectAfter.TotalSeconds:F0}s escalate={escalateAfter.TotalSeconds:F0}s " +
            $"lockProbe={lockProbe is not null} networkProbe={networkProbe is not null} recovery={recoveryWired} " +
            $"mode={(monitor is not null ? "resident" : "local")}");
        return Task.FromResult<IReadOnlyList<IPerceptionSource>>([source]);
    }
}