namespace JoinCode.ChatCommands;

/// <summary>
/// 聊天命令特性 — 用于自动注册，Category 声明命令分类（特性解耦，无需中央映射表）。
/// 从 CLI 抽取到 Abstractions 共享库，CLI 与 GUI 均可引用。
/// 源码生成器扫描此特性标记的类，自动生成命令注册代码与命令元数据目录。
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ChatCommandAttribute : Attribute {
    /// <summary>获取命令名称。</summary>
    public required string Name { get; init; }

    /// <summary>获取命令描述。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>获取命令用法说明。</summary>
    public string Usage { get; init; } = string.Empty;

    /// <summary>获取命令别名数组。</summary>
    public string[] Aliases { get; init; } = Array.Empty<string>();

    /// <summary>获取参数提示。</summary>
    public string ArgumentHint { get; init; } = string.Empty;

    /// <summary>
    /// 典型用法示例 — /help &lt;命令&gt; 逐行展示，帮助用户照抄验证；只写真实可执行的完整命令。
    /// </summary>
    public string[] Examples { get; init; } = Array.Empty<string>();

    /// <summary>获取命令是否隐藏。</summary>
    public bool IsHidden { get; init; }

    /// <summary>
    /// 命令是否当前可用 — 对齐 TS CommandBase.isEnabled()
    /// 特性声明为静态值，动态门控需在命令类中 override IsEnabled 属性
    /// </summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>
    /// 是否无需登录即可执行 — 仅用于本地诊断、帮助和会话管理等命令。
    /// </summary>
    public bool IsAvailableWithoutLogin { get; init; }

    /// <summary>
    /// 命令分类 — 每个命令自己声明，源码生成器自动提取，无需中央映射表
    /// </summary>
    public ChatCommandCategory Category { get; init; } = ChatCommandCategory.Other;

    /// <summary>
    /// 是否暴露给 LLM/MCP — true 时斜杠命令也可被 AI 调用
    /// </summary>
    public bool ExposeToMcp { get; init; }

    /// <summary>
    /// 注入策略 — 控制命令对 AI 的可见性。默认 Slash（不注入 AI 提示词，AI 可通过 tool_search 发现）
    /// </summary>
    public ToolKind Kind { get; init; } = ToolKind.Slash;
}
