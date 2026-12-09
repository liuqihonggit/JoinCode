namespace Core.Configuration;

/// <summary>设置主模型标识</summary>
public sealed record SetPrimaryModelCmd(string ModelId) : FastModeCommand;
