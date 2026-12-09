namespace Core.Configuration;

/// <summary>查询当前生效模型标识</summary>
public sealed record GetCurrentModelQuery(TaskCompletionSource<string> Reply) : FastModeCommand;
