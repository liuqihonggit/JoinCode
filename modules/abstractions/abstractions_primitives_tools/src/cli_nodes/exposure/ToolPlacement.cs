namespace JoinCode.Abstractions.Tools;

/// <summary>工具执行放置（ADR 0267）— 决定工具在哪个进程/边界执行。</summary>
public enum ToolPlacement {
    /// <summary>宿主进程内执行：依赖会话、TODO、蜂群、压缩、门控或 MCP 连接状态。</summary>
    InProcess,

    /// <summary>独立分组可执行文件执行（或委托另一个独立 exe）：不依赖宿主状态。</summary>
    Process,

    /// <summary>外部 MCP 工具：由宿主 MCP 连接代理执行，运行时发现，不进入静态 tools 字段。</summary>
    Mcp
}

/// <summary>工具状态边界（ADR 0267）— 与放置正交，防止会话语义工具被误标为跨进程。</summary>
public enum ToolStateScope {
    /// <summary>会话内状态（TODO、蜂群、门控、压缩、权限等），只能留在宿主进程。</summary>
    Session,

    /// <summary>工作区/文件系统状态，可由独立分组 exe 读写。</summary>
    Workspace,

    /// <summary>外部系统状态（外部 MCP 服务），由宿主代理访问。</summary>
    External
}

/// <summary>分组放置声明（ADR 0267）— 组内全部工具实际 placement / state_scope 的精确集合。</summary>
/// <param name="Id">分组 id（primary 或 CLI 组 id）。</param>
/// <param name="Placements">组内出现过的放置集合（按声明顺序）。</param>
/// <param name="StateScopes">组内出现过的状态边界集合（按声明顺序）。</param>
public sealed record ToolGroupPlacement(
    string Id,
    IReadOnlyList<ToolPlacement> Placements,
    IReadOnlyList<ToolStateScope> StateScopes);