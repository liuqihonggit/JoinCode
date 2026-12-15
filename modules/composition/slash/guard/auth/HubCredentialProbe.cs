namespace JoinCode.ChatCommands;

/// <summary>
/// Hub 凭据状态探测 — /status 与 /doctor 共用：Hub 托管时本地看不到 Key，
/// 只有 Hub 知道它是否被上游拒绝；只报「由 Hub 管理」会让失效 Key 看起来正常。
/// </summary>
internal static class HubCredentialProbe {
    private const string ConfigDefaultUrl = "http://localhost:3457/config/default";

    /// <summary>Hub 无可用凭据时返回可执行提示；有可用凭据或 Hub 未启动返回 null。</summary>
    public static async Task<string?> TryGetIssueAsync(CancellationToken cancellationToken) {
        try {
            using var client = new System.Net.Http.HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("HubCredentialProbe.TimeoutMs") };
            using var response = await client.GetAsync(ConfigDefaultUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var dto = RelaxedJsonSerializer.Deserialize(json, HubConfigJsonContext.Default.HubConfigDefaultResponse);
            if (dto is not { LoggedIn: false }) return null;
            return string.IsNullOrWhiteSpace(dto.CredentialHint) ? "未配置凭据 — 运行 /login 选择供应商" : dto.CredentialHint;
        } catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException) {
            return null;
        }
    }
}