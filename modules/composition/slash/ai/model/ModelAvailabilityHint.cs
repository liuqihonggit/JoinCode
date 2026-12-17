namespace JoinCode.ChatCommands;

/// <summary>
/// 未选模型 / 空模型清单的统一口径 — Hub 托管时模型由 Hub 下发、<c>/vendor</c> 不生效，
/// 不能再把用户引到 <c>/vendor</c> 或「用 /model &lt;id&gt; 选择」这种当前做不到的下一步。
/// </summary>
internal static class ModelAvailabilityHint {
    /// <summary>当前供应商是否 Hub 托管（fresh 配置默认走 Hub）。</summary>
    public static bool IsHubManaged(string? provider) =>
        string.Equals(provider, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase);

    /// <summary>当前供应商：配置优先，空串/空白继续回落到环境变量与默认 openai。</summary>
    public static string ResolveProvider(string? configured) {
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        var fromEnv = Environment.GetEnvironmentVariable(JccEnvVar.Vendor.ToValue());
        return string.IsNullOrWhiteSpace(fromEnv) ? VendorKind.OpenAi.ToValue() : fromEnv.Trim();
    }

    /// <summary>空模型清单的排查入口（<c>/model</c>、<c>/model default</c>、<c>/model &lt;未知 id&gt;</c> 共用）。</summary>
    public static string EmptyCatalogGuide(string provider) => IsHubManaged(provider)
        ? "Hub 没有下发可用模型 — 运行 /doctor 查看 Hub 与凭据状态（Hub 模式下 /vendor 不生效）"
        : "可运行 /status 查看 API 密钥状态，或 /vendor 切换供应商后重试";

    /// <summary>
    /// 面板里「当前模型: 未设置」后的括号提示。
    /// </summary>
    /// <param name="provider">当前供应商（用于判断是否 Hub 托管）。</param>
    /// <param name="modelCount">目录模型数；<c>null</c> 表示目录不可用/未装配（无法判断），保守给出原来的选择提示；
    /// 只有目录明确为空（0）才不再叫用户去选一个不存在的模型。</param>
    /// <param name="includeStatusHint">在 /status 面板自身渲染时传 false — 不能叫用户「运行 /status」。</param>
    public static string UnsetModelSuffix(string provider, int? modelCount, bool includeStatusHint = true) {
        if (modelCount == 0) {
            if (IsHubManaged(provider)) return "Hub 没有下发可用模型，运行 /doctor 查看";
            return includeStatusHint
                ? "该供应商没有可用模型，运行 /status 查看密钥状态"
                : "该供应商没有可用模型，运行 /login 配置凭据";
        }

        return "用 /model <model-id> 选择";
    }
}