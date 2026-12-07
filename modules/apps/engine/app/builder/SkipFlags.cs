namespace JoinCode;

/// <summary>
/// 启动链路跳过开关集合 — 元命令、桥接等轻量宿主按需裁剪初始化阶段。
/// <para>把散落的多个 <c>bool</c> 启动参数收敛为单一配置对象，避免组合语义分散在调用点。</para>
/// </summary>
public sealed record SkipFlags {
    /// <summary>全量启动（默认）：不跳过任何阶段。</summary>
    public static SkipFlags None { get; } = new();

    /// <summary>跳过模型列表后台拉取（元命令不需要 LLM，避免网络请求与告警）。</summary>
    public bool ModelFetch { get; init; }

    /// <summary>跳过 Provider API Key 验证（CI 无凭据时元命令仍可运行）。</summary>
    public bool ProviderValidation { get; init; }

    /// <summary>跳过聊天相关服务构造（IChatService/ISkillService/IChatClient）。</summary>
    public bool ChatServices { get; init; }

    /// <summary>跳过工具名过滤（mcp serve 需要向外部客户端暴露全部工具）。</summary>
    public bool ToolFilter { get; init; }

    /// <summary>跳过供应商/模型配置加载（工具元命令只碰工具注册表）。</summary>
    public bool ProviderConfig { get; init; }
}