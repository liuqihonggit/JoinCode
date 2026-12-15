namespace NativeTui.Host;

/// <summary>
/// Hub 会话探测 — 只读 Hub 的 /config/default 与 /v1/models（TASK188）：
/// Hub 模式下凭据与模型都由 Hub 持有，客户端本地的 Provider.ApiKey/模型目录不能代表真实状态。
/// 超时短（2s）且失败静默返回 null — 探测失败不能把 TUI 启动拖住。
/// </summary>
internal static class HubSessionProbe {
    private const string HubBaseUrl = "http://localhost:3457";

    /// <summary>读取 Hub 登录态、完整原因与状态栏短文案；失败返回 (null, null, null)。</summary>
    internal static async Task<(bool? LoggedIn, string? CredentialHint, string? CredentialShortHint)> TryGetCredentialAsync(CancellationToken cancellationToken) {
        // 启动只等凭据态；模型目录由 EngineApplicationBuilder 的 /v1/models 请求负责，别在这里重复拉 56 个模型。
        return await TryFetchCredentialAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>一次取回登录态、完整原因、状态栏短文案与模型目录；任一失败该项为 null。</summary>
    internal static async Task<(bool? LoggedIn, string? CredentialHint, string? CredentialShortHint, List<HubModelInfo>? Models)> FetchAsync(CancellationToken cancellationToken) {
        var credential = await TryFetchCredentialAsync(cancellationToken).ConfigureAwait(false);
        var models = await TryFetchModelsAsync(cancellationToken).ConfigureAwait(false);
        return (credential.LoggedIn, credential.CredentialHint, credential.CredentialShortHint, models);
    }

    private static async Task<(bool? LoggedIn, string? CredentialHint, string? CredentialShortHint)> TryFetchCredentialAsync(CancellationToken cancellationToken) {
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("HubSessionProbe.TimeoutMs") };
            using var response = await client.GetAsync($"{HubBaseUrl}/config/default", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return (null, null, null);
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var dto = RelaxedJsonSerializer.Deserialize(json, HubConfigJsonContext.Default.HubConfigDefaultResponse);
            return (dto?.LoggedIn, dto?.CredentialHint, dto?.CredentialShortHint);
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException) {
            Diag.WriteLine($"[HUB] /config/default 探测失败: {ex.Message}");
            return (null, null, null);
        }
    }

    private static async Task<List<HubModelInfo>?> TryFetchModelsAsync(CancellationToken cancellationToken) {
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("HubSessionProbe.Timeout1Ms") };
            using var response = await client.GetAsync($"{HubBaseUrl}/v1/models", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var dto = RelaxedJsonSerializer.Deserialize(json, HubModelsJsonContext.Default.HubModelsResponse);
            return dto?.Data is { Count: > 0 } data ? data : null;
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException) {
            Diag.WriteLine($"[HUB] /v1/models 探测失败: {ex.Message}");
            return null;
        }
    }
}
