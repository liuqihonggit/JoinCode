namespace Core.Configuration;

/// <summary>查询主模型标识</summary>
public sealed record GetPrimaryModelQuery(TaskCompletionSource<string> Reply) : FastModeCommand;
