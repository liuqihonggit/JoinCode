namespace Core.Query.Perception;

/// <summary>后台任务统一感知 provider（DSG078 §9 万物皆后台）— 显式装配，不再借 di-sources 间接混入。</summary>
internal static class BackgroundPerceptionProvider {
    /// <summary>创建后台任务感知源（开关关闭返回空；缺少摘要服务时返回不可用源以便感知面显式降级）。</summary>
    public static Task<IReadOnlyList<IPerceptionSource>> CreateAsync(
        PerceptionRuntimeRequest request, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.BackgroundPerceptionEnabled) return Task.FromResult<IReadOnlyList<IPerceptionSource>>([]);
        var digest = request.ServiceProvider.GetService<IBackgroundStatusDigest>();
        IPerceptionSource source = new BackgroundPerceptionSource(digest);
        Diag.WriteLine($"[PERCEPTION] background wired digest={digest is not null}");
        return Task.FromResult<IReadOnlyList<IPerceptionSource>>([source]);
    }
}