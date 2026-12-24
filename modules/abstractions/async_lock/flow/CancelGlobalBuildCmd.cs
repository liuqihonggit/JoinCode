namespace Core.Utils;

/// <summary>取消编译请求。</summary>
public sealed record CancelGlobalBuildCmd(RequestId RequestId) : GlobalBuildCommand;
