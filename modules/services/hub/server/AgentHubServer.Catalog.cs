namespace Core.Hub.Server;

public sealed partial class AgentHubServer {
    /// <summary>
    /// 模型列表自动拉取 — 并行请求各供应商 modelsEndpoint，拉取后更新 ProviderCatalog。
    /// </summary>
    private async Task FetchModelsAsync() {
        var currentCatalog = _catalog;
        var providerNames = currentCatalog.GetProviderNames();
        if (providerNames.Count == 0) return;

        _logger?.LogInformation("[AgentHubServer] === 开始拉取模型列表 ===");

        var tasks = new List<Task<(string Name, IReadOnlyList<ModelEntry>? Models)>>(providerNames.Count);

        foreach (var name in providerNames) {
            var entry = currentCatalog[name];
            if (!HttpUrl.TryParse(entry.Endpoint, out var endpoint)) {
                // ProviderEntry.Endpoint 仍是配置 DTO 边界上的裸串（见 §4.3）；非法/缺失地址不在此抛异常，
                // 跳过该供应商的模型列表拉取并记录告警，避免破坏其余供应商的主路径。
                _logger?.LogWarning("[AgentHubServer] 供应商 {Name} 的 endpoint 非法，跳过模型列表拉取: {Endpoint}", name, entry.Endpoint);
                continue;
            }

            var resolvedKey = ResolveApiKeyForEntry(entry);
            if (resolvedKey.IsEmpty) {
                // 与 jcc 侧 ModelListFetcher 同一口径：目录里带的是供应商预设，用户通常只启用其中一个。
                // 对未启用的供应商逐个 Warning，只会把真正的问题埋掉 —— 静默按「未启用」处理。
                _logger?.LogDebug("[AgentHubServer] 拉取 {Name} 跳过：没有该供应商的凭据，按未启用处理", name);
                continue;
            }

            tasks.Add(FetchModelsForProviderAsync(name, endpoint, entry.Protocol, resolvedKey.Key));
        }

        if (tasks.Count == 0) {
            _logger?.LogInformation("[AgentHubServer] 无可拉取的供应商");
            return;
        }

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        var updatedEntries = BuildUpdatedEntries(currentCatalog, providerNames, results);

        var newCatalog = new ProviderCatalog();
        // 激活项只认用户的选择：拉模型只是补全目录，把 providerNames[0] 当激活供应商会让
        // 用户 settings.yml 里的 current.profile 在第一次拉取后被悄悄改掉。
        // 用户没选过时，仅当目录只剩一个供应商才算无歧义（与 ResolveProvider 同一口径）；
        // 多供应商时保持为空，由 /config/default 的客户端提示用户 /model 选择，
        // 而不是把注册表顺序的第一个供应商冒充成用户的选择。
        var activeProvider = !string.IsNullOrEmpty(currentCatalog.CurrentProviderName)
            ? currentCatalog.CurrentProviderName
            : (providerNames.Count == 1 ? providerNames[0] : string.Empty);
        newCatalog.UpdateProviders(updatedEntries, activeProvider);
        _catalog = newCatalog;

        _logger?.LogInformation("[AgentHubServer] === 模型列表拉取完成 ===");
        LogCatalogSummary(providerNames);
    }

    private static Dictionary<string, ProviderEntry> BuildUpdatedEntries(
        ProviderCatalog currentCatalog,
        IReadOnlyList<string> providerNames,
        (string Name, IReadOnlyList<ModelEntry>? Models)[] results) {
        var updatedEntries = new Dictionary<string, ProviderEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in providerNames) {
            var existing = currentCatalog[name];
            var fetchResult = Array.Find(results, r => r.Name == name);
            var models = fetchResult.Models ?? existing.Models;
            var currentModel = existing.CurrentModel;

            // 没有拉到模型（无凭据/网络失败）时保留配置里的当前模型：把它清空会让「模型名未变」的请求
            // 突然解析不到供应商，错误从「Key 未配置」变成「模型不属于任何供应商」，把用户引向错误方向。
            if (models.Count > 0) {
                currentModel = currentModel is null
                    ? models[0]
                    : models.FirstOrDefault(m => string.Equals(m.Id, currentModel.Id, StringComparison.OrdinalIgnoreCase)) ?? models[0];
            }

            updatedEntries[name] = new ProviderEntry(
                name: existing.Name,
                endpoint: existing.Endpoint,
                protocol: existing.Protocol,
                apiKeyEnvVar: existing.ApiKeyEnvVar,
                currentModel: currentModel,
                models: models);
        }
        return updatedEntries;
    }

    private void LogCatalogSummary(IReadOnlyList<string> providerNames) {
        foreach (var name in providerNames) {
            var entry = _catalog[name];
            _logger?.LogInformation("[AgentHubServer] {Name}: {Count} 个模型，当前: {Current}",
                name, entry.Models.Count, entry.CurrentModel?.DisplayName ?? "无");
        }
    }

    /// <summary>拉取单个供应商的模型列表。</summary>
    private async Task<(string Name, IReadOnlyList<ModelEntry>? Models)> FetchModelsForProviderAsync(
        string name, HttpUrl endpoint, string protocol, SecretString apiKey) {
        try {
            // Anthropic 的模型列表在 /v1/models（官方端点不带 /v1），其余供应商按 OpenAI 兼容口径 /models。
            var isAnthropic = string.Equals(protocol, ProtocolKindEnumConstants.Anthropic, StringComparison.OrdinalIgnoreCase);
            var url = $"{endpoint.ToString().TrimEnd('/')}/{(isAnthropic ? "v1/" : string.Empty)}models";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);

            if (isAnthropic) {
                request.Headers.Add("x-api-key", apiKey.Reveal());
                request.Headers.Add("anthropic-version", "2024-10-22");
            } else {
                request.Headers.Add("Authorization", $"Bearer {apiKey.Reveal()}");
            }

            ManagedCustomHeaders.Apply(request, await ResolveManagedHeadersAsync(_cts.Token).ConfigureAwait(false));

            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("AgentHubServer.TimeoutMs") };
            using var response = await client.SendAsync(request, _cts.Token).ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.Unauthorized) {
                // 模型列表 401 = Key 被上游拒绝，和聊天请求同一真相 — 登录门/状态提示必须据此显示「未登录」。
                // 403 不在此登记：部分供应商的模型列表有额外权限要求，403 可能只是目录不可读，聊天仍可用。
                MarkKeyRejected(name, apiKey);
                _logger?.LogWarning("[AgentHubServer] 拉取 {Name} 的模型列表返回 401 — Key 被上游拒绝", name);
                return (name, null);
            }

            if (!response.IsSuccessStatusCode) {
                _logger?.LogWarning("[AgentHubServer] 拉取 {Name} 返回 {Status}", name, (int)response.StatusCode);
                return (name, null);
            }

            _rejectedKeys.TryRemove(name, out _);
            var json = await response.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            var dto = JsonSerializer.Deserialize(json, ModelFetchJsonContext.Default.ModelListResponseDto);

            if (dto?.Data is null) return (name, null);

            var list = new List<ModelEntry>();
            foreach (var item in dto.Data) {
                if (string.IsNullOrEmpty(item.Id)) continue;
                list.Add(new ModelEntry(
                    id: item.Id,
                    displayName: item.Id,
                    contextWindow: item.ContextLength ?? 0,
                    description: item.Description ?? string.Empty));
            }

            _logger?.LogInformation("[AgentHubServer] {Name} 拉取到 {Count} 个模型", name, list.Count);
            return (name, list);
        } catch (Exception ex) {
            _logger?.LogWarning("[AgentHubServer] 拉取 {Name} 失败: {Error}", name, ex.Message);
            return (name, null);
        }
    }

    /// <summary>
    /// 启动状态报告 — 异步检查各供应商的网络连通性、API Key 配置、模型列表拉取状态。
    /// </summary>
    private async Task ReportStartupStatusAsync() {
        _logger?.LogInformation("[AgentHubServer] === 启动状态检查 ===");

        var currentCatalog = _catalog;
        foreach (var name in currentCatalog.GetProviderNames()) {
            var entry = currentCatalog[name];

            var networkOk = HttpUrl.TryParse(entry.Endpoint, out var endpoint)
                ? await CheckEndpointConnectivityAsync(endpoint).ConfigureAwait(false)
                : false;
            var resolvedKey = ResolveApiKeyForEntry(entry);
            var keyStatus = resolvedKey.IsEmpty
                ? "未配置"
                : IsKeyRejected(name, resolvedKey.Key) ? "已拒绝" : "已配置";
            var modelCount = entry.Models.Count;
            var modelStatus = modelCount > 0 ? $"{modelCount} 个模型" : "空(等待拉取)";

            _logger?.LogInformation("[AgentHubServer] {Name}: 网络={Net} | API Key={Key} | 模型={Models}",
                name,
                networkOk ? "OK" : "不可达",
                keyStatus,
                modelStatus);
        }

        _logger?.LogInformation("[AgentHubServer] === 状态检查完成 ===");
    }

    /// <summary>检查端点连通性 — 2秒超时。</summary>
    private static async Task<bool> CheckEndpointConnectivityAsync(HttpUrl endpoint) {
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("AgentHubServer.Timeout1Ms") };
            await client.GetAsync(endpoint.Value).ConfigureAwait(false);
            return true;
        } catch {
            return false;
        }
    }

}
