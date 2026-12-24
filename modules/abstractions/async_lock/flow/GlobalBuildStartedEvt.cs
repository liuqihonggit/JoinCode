namespace Core.Utils;

/// <summary>编译开始事件。</summary>
public sealed record GlobalBuildStartedEvt(RequestId RequestId, string ProjectPath) : GlobalBuildEvent;
