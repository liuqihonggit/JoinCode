namespace Core.Utils;

/// <summary>入队编译请求。</summary>
public sealed record EnqueueGlobalBuildCmd(GlobalBuildRequest Request, TaskCompletionSource<GlobalBuildResult>? Tcs = null) : GlobalBuildCommand;
