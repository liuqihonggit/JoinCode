namespace Core.Utils;

/// <summary>全局构建执行委托 — 执行一次全局构建请求，返回编译结果。</summary>
public delegate ValueTask<GlobalBuildResult> GlobalBuildExecutor(GlobalBuildRequest request, CancellationToken ct);