namespace Core.Configuration;

/// <summary>快速模式变更输出事件(Actor 输出流)</summary>
public sealed record FastModeChangedEvt(bool IsFastModeActive, string ActiveModelId, string InactiveModelId);
