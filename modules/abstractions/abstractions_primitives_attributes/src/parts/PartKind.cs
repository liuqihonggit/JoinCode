namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 零件种类 — 「一个可被实现、可被引用的代码单元」进入系统时的身份。
/// <para>
/// ADR 0178 D1：全量登记，不等于全量可组合。节点类（<see cref="Middleware"/> 起至
/// <see cref="CommandGroup"/>）与 <see cref="Service"/> 参与 YAML 组合；
/// <see cref="Tool"/>、<see cref="ToolGroup"/>、<see cref="CliCommand"/> 由工具/命令表面统一管理；
/// <see cref="Leaf"/> 只登记不装配（渲染/UI/终端原语、纯库、DTO）。
/// </para>
/// </summary>
public enum PartKind {
    /// <summary>中间件 — 顺序叠加，由 profile priority 决定执行次序。</summary>
    Middleware = 0,

    /// <summary>守卫 — 顺序叠加且可短路。</summary>
    Guard = 1,

    /// <summary>提供者 — 互斥契约，同一消费点只能选一个。</summary>
    Provider = 2,

    /// <summary>角色 — 互斥契约。</summary>
    Role = 3,

    /// <summary>能力 — 存在即提供（capability）。</summary>
    Capability = 4,

    /// <summary>命令分组 — 按分类聚合。</summary>
    CommandGroup = 5,

    /// <summary>工具 — 由 <c>[McpTool]</c> 与 <c>resources/tools/*</c> 管理。</summary>
    Tool = 6,

    /// <summary>工具组 — 13 个隔离 exe 组的声明面。</summary>
    ToolGroup = 7,

    /// <summary>CLI 子命令 — <c>cli-commands</c> 契约节点。</summary>
    CliCommand = 8,

    /// <summary>服务 — DI 容器注册（<c>[Register]</c>），可由 YAML 禁用/覆盖生命周期。</summary>
    Service = 9,

    /// <summary>叶子 — 只登记、不参与组合（渲染原语、纯算法库、DTO）。</summary>
    Leaf = 10
}
