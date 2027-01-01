
namespace JoinCode.Abstractions.Configuration.Providers;

/// <summary>
/// LLM Provider 配置类 - 支持多 Provider
/// </summary>
public sealed record ProviderConfig {
    /// <summary>
    /// 供应商身份 — 由 VendorKind 枚举定义
    /// 决定 auth key/模型列表/显示名
    /// </summary>
    [Required]
    public string Vendor { get; set; } = string.Empty;

    /// <summary>
    /// 协议 — openai-compatible/anthropic/azure/agnes
    /// 决定 API 格式/认证/端点路径/QueryService 分派
    /// <para>可原地写：运行期切供应商要换协议（ADR 0170）。写点集中在 IProviderSwitchService 一处，
    /// 之后由 ProviderRoutingQueryService 按指纹重建实现 —— 改这里不等于换实现，别在别处改。</para>
    /// </summary>
    [Required]
    public string Protocol { get; set; } = string.Empty;

    /// <summary>
    /// API Key（可运行时更新：GUI 模型页保存密钥后写回，下一次请求即生效）
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// 模型 ID
    /// </summary>
    public string ModelId { get; set; } = string.Empty;

    /// <summary>
    /// API 端点（Azure/商汤等需要）
    /// <para>可原地写：切换供应商必须让端点跟随（ADR 0170）；JCC_ENDPOINT 显式设置时切换会保留它。</para>
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// 是否启用 OAuth Token 支持（Anthropic）
    /// </summary>
    public bool EnableOAuthTokenSupport { get; init; } = false;

    /// <summary>
    /// 组织 ID（OpenAI 可选）
    /// </summary>
    public string? OrganizationId { get; init; }

    /// <summary>
    /// API 版本（Azure 可选）
    /// </summary>
    public string? ApiVersion { get; init; } = "2024-02-01";

    /// <summary>
    /// 供应商枚举 — 从 Vendor 字符串推导
    /// </summary>
    public VendorKind VendorKind => VendorKindExtensions.FromValue(Vendor) ?? default;

    /// <summary>
    /// 协议枚举 — 从 Protocol 字符串推导，决定 QueryService 分派
    /// </summary>
    public ProtocolKind ProtocolKind => ProtocolKindExtensions.FromValue(Protocol) ?? default;

    /// <summary>
    /// Provider 完整定义 — 由 ConfigLoader 在加载时注入，QueryService 等消费者通过此属性访问 Provider 知识
    /// <para>可原地写：切换供应商要换成目标供应商的定义（ADR 0170）。</para>
    /// </summary>
    public IProviderDefinition? Definition { get; set; }

    /// <summary>
    /// 企业托管动态请求头命令 — 仅由 managed-settings 的 customHeadersHelper 派生；
    /// 每次 LLM 请求前执行命令，stdout JSON 键值对作为额外 HTTP 请求头。
    /// </summary>
    public string? CustomHeadersHelper { get; init; }

    /// <summary>
    /// Agent 标识符 — Hub 模式下标识当前 jcc 实例，用于 Agent 间消息路由
    /// </summary>
    public AgentId AgentId { get; init; } = AgentId.Empty;
}