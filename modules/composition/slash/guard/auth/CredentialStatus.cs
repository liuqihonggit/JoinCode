
namespace JoinCode.ChatCommands;

/// <summary>凭据来源 — 决定「有没有可用密钥」这句话该怎么讲。</summary>
public enum CredentialSource {
    /// <summary>本机 Hub 持有凭据（auth.yml），jcc 本地不存 Key。</summary>
    Hub,

    /// <summary>本地确有密钥（配置或供应商专属环境变量）。</summary>
    LocalKey,

    /// <summary>两条路都没有 —— 只能提示去登录。</summary>
    Missing,
}

/// <summary>
/// 凭据可用性判定 — /status 与 /doctor 共用同一真相。
/// <para>此前 /status 只看 <c>ResolveApiKeyFromEnv</c>（仅环境变量），而请求路径走
/// <c>ConfigLoader</c>（auth.yml 低优先 + 环境变量高优先）或本机 Hub（凭据在 auth.yml）——
/// 于是登录过的用户在 /status 里看到「未配置」告警色，同一个事实在 /doctor 里却是
/// 「凭据与端点由本机 Hub 管理」，两条入口互相矛盾（ADR 0201 D1「关键信息不可信」/ D3「同类操作必须可预测」）。</para>
/// <para>判定顺序对齐请求路径：Hub 协议 → 本地配置/环境变量 → 都没有才说未配置。</para>
/// </summary>
public readonly record struct CredentialStatus(CredentialSource Source, string Display) {
    /// <summary>是否存在可用凭据（Hub 托管视为可用：本地看不到 Key 不等于没有 Key）。</summary>
    public bool Available => Source != CredentialSource.Missing;

    /// <summary>是否需要在界面上按告警色呈现（只有真缺失才告警）。</summary>
    public bool IsWarning => Source == CredentialSource.Missing;

    /// <summary>
    /// 解析当前会话的凭据状态。
    /// </summary>
    /// <param name="providerConfig">运行态供应商配置（<c>WorkflowConfig.Provider</c>，含 Protocol 与已解析的 ApiKey）。</param>
    /// <param name="definition">供应商定义（仅用于兜底读环境变量；可空）。</param>
    public static CredentialStatus Resolve(ProviderConfig? providerConfig, IProviderDefinition? definition) {
        if (string.Equals(providerConfig?.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase)) {
            // TASK211 — 不写「auth.yml」：Hub 的凭据可能来自 auth.yml 也可能来自供应商环境变量
            // （真机：auth.yml 五个供应商全空，只有 DEEPSEEK_API_KEY 有值），点名文件会把用户引到错的地方。
            return new CredentialStatus(CredentialSource.Hub, "由本机 Hub 管理（客户端不可见）");
        }

        if (!string.IsNullOrWhiteSpace(providerConfig?.ApiKey)
            || !string.IsNullOrWhiteSpace(definition?.ResolveApiKeyFromEnv())) {
            return new CredentialStatus(CredentialSource.LocalKey, "已配置");
        }

        return new CredentialStatus(CredentialSource.Missing, "未配置（运行 /login）");
    }
}
