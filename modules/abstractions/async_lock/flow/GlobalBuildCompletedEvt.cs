namespace Core.Utils;

/// <summary>编译完成事件。</summary>
public sealed record GlobalBuildCompletedEvt(GlobalBuildResult Result) : GlobalBuildEvent;
