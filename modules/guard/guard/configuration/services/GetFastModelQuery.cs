namespace Core.Configuration;

/// <summary>查询快速模型标识</summary>
public sealed record GetFastModelQuery(TaskCompletionSource<string> Reply) : FastModeCommand;
