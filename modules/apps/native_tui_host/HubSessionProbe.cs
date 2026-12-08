namespace NativeTui.Host;

/// <summary>
/// Hub 会话探测 — 只读 Hub 的 /config/default 与 /v1/models（TASK188）：
/// Hub 模式下凭据与模型都由 Hub 持有，客户端本地的 Provider.ApiKey/模型目录不能代表真实状态。
/// 超时短（2s）且失败静默返回 null — 探测失败不能把 TUI 启动拖住。
/// </summary>
internal static class HubSessionProbe {
    private const string HubBaseUrl = "http://localhost:3457";

    /// <summary>读取 Hub 登录态（目录里是否有任意供应商凭据）；失败返回 null。</summary>
    internal static async Task<bool?> TryGetLoggedInAsync(CancellationToken cancellationToken) {
        var status = await FetchAsync(cancellationToken).ConfigureAwait(false);
        return status.LoggedIn;
    }

    /// <summary>一次取回登录态与模型目录；任一失败该项为 null。</summary>
    internal static async Task<(bool? LoggedIn, List<HubModelInfo>? Models)> FetchAsync(CancellationToken cancellationToken) {
        var loggedIn = await TryFetchLoggedInAsync(cancellationToken).ConfigureAwait(false);
        var models = await TryFetchModelsAsync(cancellationToken).ConfigureAwait(false);
        return (loggedIn, models);
    }

    private static async Task<bool?> TryFetchLoggedInAsync(CancellationToken cancellationToken) {
        try {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await client.GetAsync($"{HubBaseUrl}/config/default", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var dto = RelaxedJsonSerializer.Deserialize(json, HubConfigJsonContext.Default.HubConfigDefaultResponse);
            return dto?.LoggedIn;
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) {
            Diag.WriteLine($"[HUB] /config/default 探测失败: {ex.Message}");
            return null;
        }
    }

    private static async Task<List<HubModelInfo>?> TryFetchModelsAsync(CancellationToken cancellationToken) {
        try {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await client.GetAsync($"{HubBaseUrl}/v1/models", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var dto = RelaxedJsonSerializer.Deserialize(json, HubModelsJsonContext.Default.HubModelsResponse);
            return dto?.Data is { Count: > 0 } data ? data : null;
        } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) {
            Diag.WriteLine($"[HUB] /v1/models 探测失败: {ex.Message}");
            return null;
        }
    }
}
