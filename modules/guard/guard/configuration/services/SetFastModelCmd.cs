namespace Core.Configuration;

/// <summary>设置快速模型标识</summary>
public sealed record SetFastModelCmd(string ModelId) : FastModeCommand;
