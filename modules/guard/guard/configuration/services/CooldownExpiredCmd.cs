namespace Core.Configuration;

/// <summary>冷却计时器到期(ActorTimers 回投,内部消息)</summary>
internal sealed record CooldownExpiredCmd : FastModeCommand;
