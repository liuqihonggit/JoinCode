namespace Core.Hub.Server;

public sealed partial class AgentHubServer {

    private async Task HandleModelsAsync(HttpListenerContext context) {
        var models = new List<HubModelInfo>();
        var currentCatalog = _catalog;
        var usableProviders = UsableProviderNames().ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var name in currentCatalog.GetProviderNames()) {
            var entry = currentCatalog[name];
            var available = usableProviders.Contains(name);

            foreach (var model in entry.Models) {
                models.Add(new HubModelInfo {
                    Name = model.Id,
                    Provider = name,
                    OwnedBy = name,
                    ContextWindow = model.ContextWindow,
                    Available = available
                });
            }

            if (entry.CurrentModel is not null) {
                var currentId = entry.CurrentModel.Id;
                var exists = models.Any(m => m.Name == currentId && m.Provider == name);
                if (!exists) {
                    models.Add(new HubModelInfo {
                        Name = currentId,
                        Provider = name,
                        OwnedBy = name,
                        ContextWindow = entry.CurrentModel.ContextWindow,
                        Available = available
                    });
                }
            }
        }

        await WriteJsonResponseAsync(context.Response, new HubModelsResponse { Data = models }).ConfigureAwait(false);
    }

    /// <summary>
    /// /config/default — 下发默认供应商配置，供客户端首次启动时获取
    /// </summary>
    private async Task HandleConfigDefaultAsync(HttpListenerContext context) {
        var currentCatalog = _catalog;
        var vendors = new Dictionary<string, VendorConfigEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in currentCatalog.GetProviderNames()) {
            var entry = currentCatalog[name];
            vendors[name] = new VendorConfigEntry {
                Provider = name,
                Protocol = entry.Protocol,
                Endpoint = entry.Endpoint,
                ApiKeyEnvVar = entry.ApiKeyEnvVar ?? string.Empty,
                Model = entry.CurrentModel?.Id ?? string.Empty,
                Models = entry.Models.Select(m => new VendorModelEntry {
                    Id = m.Id,
                    DisplayName = m.DisplayName,
                    ContextWindow = m.ContextWindow,
                }).ToList(),
            };
        }

        var credentialHints = BuildCredentialHints();
        var response = new HubConfigDefaultResponse {
            Vendor = vendors,
            CurrentProfile = currentCatalog.CurrentProviderName,
            LoggedIn = credentialHints.Full is null,
            CredentialHint = credentialHints.Full,
            CredentialShortHint = credentialHints.Short,
        };

        await WriteJsonResponseAsync(context.Response, response).ConfigureAwait(false);
    }

    private async Task HandleChatCompletionsAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var requestBody = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(requestBody)) {
            context.Response.StatusCode = 400;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "Empty request body" }).ConfigureAwait(false);
            return;
        }
        await AwaitFirstModelFetchAsync().ConfigureAwait(false);
        var providerName = ResolveProvider(requestBody);
        if (string.IsNullOrEmpty(providerName) || !_catalog.TryGet(providerName, out var entry)) {
            await WriteUnknownProviderErrorAsync(context, requestBody).ConfigureAwait(false);
            return;
        }
        var resolvedKey = ResolveApiKeyForEntry(entry);
        var apiKey = resolvedKey.Key;
        if (resolvedKey.IsEmpty) {
            await WriteMissingKeyErrorAsync(context, providerName).ConfigureAwait(false);
            return;
        }
        var isAnthropic = string.Equals(entry.Protocol, ProtocolKindEnumConstants.Anthropic, StringComparison.OrdinalIgnoreCase);
        var isStream = requestBody.Contains("\"stream\":true") || requestBody.Contains("\"stream\": true");
        try {
            await ForwardChatRequestAsync(context, entry, providerName, requestBody, resolvedKey, apiKey, isAnthropic, isStream, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogError(ex, "[AgentHubServer] 转发请求到 Provider '{Provider}' 失败", providerName);
            var baseException = ex.GetBaseException();
            var detail = string.IsNullOrWhiteSpace(baseException.Message) ? ex.Message : baseException.Message;
            context.Response.StatusCode = 502;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse {
                Error = $"供应商 '{providerName}' 上游连接中断或请求发送失败：{detail} —— 检查网络连接与 API 服务状态后重试（也可运行 /doctor 看完整诊断）；若问题持续，运行 /model 换供应商",
            }).ConfigureAwait(false);
        }
    }

    private async Task WriteUnknownProviderErrorAsync(HttpListenerContext context, string requestBody) {
        var known = string.Join(", ", _catalog.GetProviderNames());
        var model = ExtractModel(requestBody);
        context.Response.StatusCode = 400;
        await WriteJsonResponseAsync(context.Response, new HubErrorResponse {
            Error = BuildCredentialHints().Full
                ?? (!HasAnyModel()
                    ? "已检测到可用凭据，但 Hub 还没从上游拉到任何模型 —— 检查网络与凭据是否有效，或运行 /login 重新登录后再试"
                    : string.IsNullOrEmpty(model)
                        ? $"请求未指定模型，且 Hub 侧有多个供应商（{known}）无法判定 —— 请在 jcc 里运行 /model 选择模型"
                        : $"模型 '{model}' 不属于任何已配置供应商（{known}）—— 请在 jcc 里运行 /model 重新选择"),
        }).ConfigureAwait(false);
    }

    private async Task WriteMissingKeyErrorAsync(HttpListenerContext context, string providerName) {
        context.Response.StatusCode = 401;
        var configured = UsableProviderNames();
        await WriteJsonResponseAsync(context.Response, new HubErrorResponse {
            Error = configured.Length > 0
                ? $"供应商 '{providerName}' 的 API Key 未配置 —— 可直接切到有可用凭据的供应商：/model（{string.Join(", ", configured)}），或在 jcc 里运行 /login {providerName}（Hub 即时生效）"
                : BuildCredentialHints().Full ?? $"供应商 '{providerName}' 的 API Key 未配置 —— 在 jcc 里运行 /login {providerName}（Hub 即时生效）",
        }).ConfigureAwait(false);
    }

    private async Task ForwardChatRequestAsync(HttpListenerContext context, ProviderEntry entry, string providerName, string requestBody, ResolvedApiKey resolvedKey, SecretString apiKey, bool isAnthropic, bool isStream, CancellationToken cancellationToken) {
        using var handler = SocketsHttpHandlerFactory.CreateWithDnsRefresh();
        using var client = new HttpClient(handler) {
            Timeout = FeatureFlagCatalog.GetTimeSpan("AgentHubServer.Timeout2Ms"),
            BaseAddress = new Uri(entry.Endpoint)
        };
        var managedHeaders = await ResolveManagedHeadersAsync(cancellationToken).ConfigureAwait(false);
        if (isAnthropic) {
            client.DefaultRequestHeaders.Add("x-api-key", apiKey.Reveal());
            client.DefaultRequestHeaders.Add("anthropic-version", "2024-10-22");
            await ForwardAnthropicAsync(context, client, entry, requestBody, resolvedKey, managedHeaders, cancellationToken).ConfigureAwait(false);
            return;
        }
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey.Reveal()}");
        using var content = new StringContent(requestBody, Encoding.UTF8, "application/json");
        using var upstreamRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions") { Content = content };
        ManagedCustomHeaders.Apply(upstreamRequest, managedHeaders);
        var upstreamResponse = await client.SendAsync(
            upstreamRequest,
            isStream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead,
            cancellationToken).ConfigureAwait(false);
        if (upstreamResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) {
            var rejectedBody = await upstreamResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            MarkKeyRejected(providerName, apiKey);
            context.Response.StatusCode = (int)upstreamResponse.StatusCode;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse {
                Error = BuildKeyRejectedMessage(providerName, rejectedBody, resolvedKey),
            }).ConfigureAwait(false);
            return;
        }

        if (!upstreamResponse.IsSuccessStatusCode) {
            var failureBody = await upstreamResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            context.Response.StatusCode = (int)upstreamResponse.StatusCode;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse {
                Error = BuildUpstreamFailureMessage(providerName, upstreamResponse.StatusCode, upstreamResponse.ReasonPhrase, failureBody),
            }).ConfigureAwait(false);
            return;
        }

        await RelayUpstreamResponseAsync(context, upstreamResponse, providerName, isStream, cancellationToken).ConfigureAwait(false);
    }

    private async Task RelayUpstreamResponseAsync(HttpListenerContext context, HttpResponseMessage upstreamResponse, string providerName, bool isStream, CancellationToken cancellationToken) {
        _rejectedKeys.TryRemove(providerName, out _);
        context.Response.StatusCode = (int)upstreamResponse.StatusCode;
        foreach (var header in upstreamResponse.Headers) context.Response.Headers[header.Key] = string.Join(", ", header.Value);
        if (isStream) {
            context.Response.ContentType = "text/event-stream";
            var upstreamStream = await upstreamResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var upstreamReader = new StreamReader(upstreamStream);
            using var responseStream = context.Response.OutputStream;
            using var responseWriter = new StreamWriter(responseStream);
            string? line;
            while ((line = await upstreamReader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null) {
                await responseWriter.WriteLineAsync(line).ConfigureAwait(false);
                await responseWriter.FlushAsync().ConfigureAwait(false);
            }
        } else {
            context.Response.ContentType = "application/json";
            var responseBody = await upstreamResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var buffer = Encoding.UTF8.GetBytes(responseBody);
            await context.Response.OutputStream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            context.Response.Close();
        }
    }

    /// <summary>
    /// Anthropic 上游转发 — 客户端发 OpenAI Chat Completions，上游只认 <c>/v1/messages</c>：
    /// 请求体先翻译（system/tool_calls/tool_result/tools/thinking），响应再翻回 OpenAI（JSON 或 SSE）。
    /// 非 2xx 时把 Anthropic 错误体翻成 OpenAI error 形状，客户端排障看到的仍是标准结构。
    /// </summary>
    private async Task ForwardAnthropicAsync(
        HttpListenerContext context,
        HttpClient client,
        ProviderEntry entry,
        string requestBody,
        ResolvedApiKey resolvedKey,
        IReadOnlyDictionary<string, string>? managedHeaders,
        CancellationToken cancellationToken) {
        using var doc = JsonDocument.Parse(requestBody);
        var isStream = AnthropicProtocolTranslator.IsStream(doc.RootElement);
        var anthropicBody = AnthropicProtocolTranslator.TranslateRequest(doc.RootElement);

        using var content = new StringContent(anthropicBody, Encoding.UTF8, "application/json");
        using var upstreamRequest = new HttpRequestMessage(
            HttpMethod.Post, $"{entry.Endpoint.TrimEnd('/')}/v1/messages") { Content = content };
        ManagedCustomHeaders.Apply(upstreamRequest, managedHeaders);

        var upstreamResponse = await client.SendAsync(
            upstreamRequest,
            isStream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead,
            cancellationToken).ConfigureAwait(false);

        // Anthropic 上游的 Key 拒绝与 OpenAI 兼容路径同一套用户体验：点明供应商、保留上游原句、按 Key 来源给下一步。
        if (upstreamResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) {
            await WriteKeyRejectedResponseAsync(context, upstreamResponse, entry, resolvedKey, cancellationToken).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = (int)upstreamResponse.StatusCode;

        foreach (var header in upstreamResponse.Headers)
            context.Response.Headers[header.Key] = string.Join(", ", header.Value);

        if (!upstreamResponse.IsSuccessStatusCode) {
            await WriteUpstreamErrorAsync(context, upstreamResponse, cancellationToken).ConfigureAwait(false);
            return;
        }

        _rejectedKeys.TryRemove(entry.Name, out _);

        if (isStream) {
            await ForwardAnthropicStreamAsync(context, upstreamResponse, cancellationToken).ConfigureAwait(false);
        } else {
            await ForwardAnthropicJsonAsync(context, upstreamResponse, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WriteKeyRejectedResponseAsync(
        HttpListenerContext context,
        HttpResponseMessage upstreamResponse,
        ProviderEntry entry,
        ResolvedApiKey resolvedKey,
        CancellationToken cancellationToken) {
        var rejectedBody = await upstreamResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        MarkKeyRejected(entry.Name, resolvedKey.Key);
        context.Response.StatusCode = (int)upstreamResponse.StatusCode;
        await WriteJsonResponseAsync(context.Response, new HubErrorResponse {
            Error = BuildKeyRejectedMessage(entry.Name, rejectedBody, resolvedKey),
        }).ConfigureAwait(false);
    }

    private async Task WriteUpstreamErrorAsync(
        HttpListenerContext context, HttpResponseMessage upstreamResponse, CancellationToken cancellationToken) {
        var errorBody = await upstreamResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        context.Response.ContentType = "application/json";
        var errorBuffer = Encoding.UTF8.GetBytes(AnthropicProtocolTranslator.TranslateError(errorBody));
        await context.Response.OutputStream.WriteAsync(errorBuffer, cancellationToken).ConfigureAwait(false);
        context.Response.Close();
    }

    private async Task ForwardAnthropicStreamAsync(
        HttpListenerContext context, HttpResponseMessage upstreamResponse, CancellationToken cancellationToken) {
        context.Response.ContentType = "text/event-stream";
        var upstreamStream = await upstreamResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var upstreamReader = new StreamReader(upstreamStream);
        using var responseStream = context.Response.OutputStream;
        using var responseWriter = new StreamWriter(responseStream);

        var translator = new AnthropicStreamEventTranslator();
        string? line;
        while (!translator.IsCompleted &&
               (line = await upstreamReader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null) {
            if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
            var translated = translator.Translate(line[6..]);
            if (translated is null) continue;
            await responseWriter.WriteLineAsync($"data: {translated}").ConfigureAwait(false);
            await responseWriter.WriteLineAsync().ConfigureAwait(false);
            await responseWriter.FlushAsync().ConfigureAwait(false);
        }

        // 只有正常收到 message_stop 才封口 [DONE]；上游异常断流保留无 [DONE] 信号供客户端诊断截断
        if (translator.IsCompleted) {
            await responseWriter.WriteLineAsync("data: [DONE]").ConfigureAwait(false);
            await responseWriter.WriteLineAsync().ConfigureAwait(false);
            await responseWriter.FlushAsync().ConfigureAwait(false);
        }
    }

    private async Task ForwardAnthropicJsonAsync(
        HttpListenerContext context, HttpResponseMessage upstreamResponse, CancellationToken cancellationToken) {
        context.Response.ContentType = "application/json";
        var responseBody = await upstreamResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var buffer = Encoding.UTF8.GetBytes(AnthropicProtocolTranslator.TranslateResponse(responseBody));
        await context.Response.OutputStream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        // HttpListener 必须显式 Close 才结束响应 — 否则客户端读 body 挂到超时
        context.Response.Close();
    }

    /// <summary>冷启动等首次模型拉取的预算 — 超出后照常返回「没拉到模型」，不把请求挂死。</summary>
    private static readonly TimeSpan FirstModelFetchBudget = FeatureFlagCatalog.GetTimeSpan("AgentHubServer.FirstModelFetchBudgetMs");

    /// <summary>
    /// 等待首次模型拉取（仅当它还在进行中）— 已有模型或拉取已结束则立即返回。
    /// <para>只在「目录空 + 拉取未完成」时等待：拉取已结束仍为空，说明确实拉不到（网络/凭据问题），
    /// 那时让请求走错误分支给出准确文案，比继续挂着更有用。</para>
    /// </summary>
    private async Task AwaitFirstModelFetchAsync() {
        if (HasAnyModel()) {
            return;
        }

        if (_modelFetchTask is not { IsCompleted: false } running) {
            return;
        }

        await Task.WhenAny(running, Task.Delay(FirstModelFetchBudget)).ConfigureAwait(false);
    }

    /// <summary>有凭据且未被上游拒绝的供应商 —— 401 建议只应指向这些：
    /// 指向「有 Key 但 Key 已失效」的供应商，等于把用户从一条 401 引到另一条 401。</summary>
    private string[] UsableProviderNames() {
        var currentCatalog = _catalog;
        return [.. currentCatalog.GetProviderNames()
            .Where(name => {
                var resolved = ResolveApiKeyForEntry(currentCatalog[name]);
                return !resolved.IsEmpty && !IsKeyRejected(name, resolved.Key);
            })];
    }

    /// <summary>无可用凭据时的完整提示与状态栏短文案（Full 为 null = 至少一个供应商可用）。
    /// 只报「未配置」会把失效 Key 说成没登录；只报「已配置」又会把失效 Key 说成已登录 —— 必须按来源给下一步。</summary>
    private (string? Full, string? Short) BuildCredentialHints() {
        var currentCatalog = _catalog;
        var rejected = new List<string>();
        var rejectedEnvVars = new List<string>();
        var configuredCount = 0;
        var anyEnvironment = false;
        foreach (var name in currentCatalog.GetProviderNames()) {
            var resolved = ResolveApiKeyForEntry(currentCatalog[name]);
            if (resolved.IsEmpty) continue;
            configuredCount++;
            if (!IsKeyRejected(name, resolved.Key)) return (null, null);
            var envVarName = resolved.EnvironmentVariableName;
            if (!string.IsNullOrEmpty(envVarName)) {
                anyEnvironment = true;
                rejectedEnvVars.Add(envVarName);
                rejected.Add($"{name}（环境变量 {envVarName}）");
            } else {
                rejected.Add(name);
            }
        }

        if (configuredCount == 0) {
            var providers = string.Join(", ", currentCatalog.GetProviderNames());
            return ($"尚未配置任何供应商凭据 —— 在 jcc 里运行 /login <供应商>（可用：{providers}）",
                "未登录 · 未配置凭据，运行 /login");
        }

        if (anyEnvironment) {
            return ($"凭据已被上游拒绝：{string.Join("、", rejected)} —— 请更新对应环境变量后重启 jcchub（或结束 Hub 让 jcc 自动拉起）",
                $"未登录 · 更新 {string.Join("、", rejectedEnvVars)} 后重启 jcchub");
        }

        return ($"凭据已被上游拒绝：{string.Join("、", rejected)} —— 在 jcc 里运行 /login 重新配置",
            "未登录 · 运行 /login 更新凭据");
    }

    /// <summary>这把 Key 是否已被上游拒绝（只认同一个 Key 值 — /login 换新 Key 后自动解除）。</summary>
    private bool IsKeyRejected(string providerName, SecretString apiKey) =>
        _rejectedKeys.TryGetValue(providerName, out var rejected)
        && rejected == apiKey;

    /// <summary>登记被上游拒绝的 Key（不落盘：会话内有效，Hub 重启即重试）。</summary>
    private void MarkKeyRejected(string providerName, SecretString apiKey) => _rejectedKeys[providerName] = apiKey;

    /// <summary>上游拒绝 Key 的错误文案 —— 保留上游原句（便于核对），补上供应商名与下一步。
    /// 下一步按 Key 来源分叉：环境变量优先级高于 auth.yml，此时让用户 /login 是死胡同。</summary>
    private static string BuildKeyRejectedMessage(string providerName, string upstreamBody, ResolvedApiKey resolvedKey) {
        var detail = ExtractUpstreamMessage(upstreamBody);
        if (string.IsNullOrWhiteSpace(detail)) {
            detail = "上游未返回详情";
        }

        var nextStep = resolvedKey.FromEnvironment
            ? $"该 Key 来自环境变量 {resolvedKey.EnvironmentVariableName}（优先级高于登录写入）：更新该环境变量后重启 jcchub（或结束 Hub 让 jcc 自动拉起）"
            : $"在 jcc 里运行 /login {providerName} 更新凭据";
        return $"供应商 '{providerName}' 的 API Key 被上游拒绝（可能已失效、欠费或被封禁）：{detail} —— {nextStep}，或运行 /model 换供应商";
    }

    /// <summary>上游非鉴权类失败（5xx/429/网关重置等）的错误文案 —— 保留状态码/原因短语/上游原句，补供应商名与下一步，
    /// 避免空体到达客户端时只剩裸状态码与「(空响应体)」。</summary>
    private static string BuildUpstreamFailureMessage(string providerName, HttpStatusCode statusCode, string? reasonPhrase, string upstreamBody) {
        var reason = string.IsNullOrWhiteSpace(reasonPhrase) ? string.Empty : $"（{reasonPhrase}）";
        var detail = ExtractUpstreamMessage(upstreamBody);
        var detailClause = string.IsNullOrWhiteSpace(detail)
            ? string.Empty
            : $"：{detail}";
        if (string.IsNullOrEmpty(detailClause) && string.IsNullOrWhiteSpace(reasonPhrase)) {
            detailClause = "：上游未返回详情";
        }

        var status = (int)statusCode;
        var nextStep = statusCode == HttpStatusCode.TooManyRequests
            ? "上游限流，请稍后重试；"
            : "检查网络连接与 API 服务状态后重试（也可运行 /doctor 看完整诊断）；";
        return $"供应商 '{providerName}' 上游返回 HTTP {status}{reason}{detailClause} —— {nextStep}若问题持续，运行 /model 换供应商";
    }

    /// <summary>从上游错误体取一句可读的话（JSON error.message 优先；非 JSON 截断原文）。</summary>
    private static string ExtractUpstreamMessage(string body) {
        string? fromJson = null;
        try {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error)) {
                if (error.ValueKind == JsonValueKind.String) {
                    fromJson = error.GetString();
                } else if (error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String) {
                    fromJson = message.GetString();
                }
            }
        } catch (JsonException) {
            // 非 JSON（HTML 错误页 / 纯文本）—— 退到单行截断，不让解析失败吞掉上游信息
            fromJson = null;
        }

        if (!string.IsNullOrWhiteSpace(fromJson)) {
            return fromJson;
        }

        var singleLine = body.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length > 160 ? string.Concat(singleLine.AsSpan(0, 160), "…") : singleLine;
    }

    /// <summary>目录里是否有任意供应商拉到了模型 —— 有凭据但零模型时指引 /model 同样是死胡同。</summary>
    private bool HasAnyModel() {
        var currentCatalog = _catalog;
        foreach (var name in currentCatalog.GetProviderNames()) {
            if (currentCatalog[name].Models.Count > 0)
                return true;
        }
        return false;
    }

    /// <summary>从请求体解析供应商 — 通过模型名匹配 ProviderCatalog 中的模型。</summary>
    private string ResolveProvider(string requestBody) {
        var model = ExtractModel(requestBody);
        var currentCatalog = _catalog;
        var providerNames = currentCatalog.GetProviderNames();

        foreach (var name in providerNames) {
            var entry = currentCatalog[name];
            if (entry.Models.Any(m => string.Equals(m.Id, model, StringComparison.OrdinalIgnoreCase)))
                return name;
            if (entry.CurrentModel is not null && string.Equals(entry.CurrentModel.Id, model, StringComparison.OrdinalIgnoreCase))
                return name;
        }

        // 只有一个供应商时兜底它（无歧义）；多供应商下再兜 catalog[0] 会把请求悄悄发给
        // 用户从没选过的供应商，报出来的 401 也跟着指错地方（TASK185 真机：--vendor deepseek 却报 sensenova 未配置）。
        return providerNames.Count == 1 ? providerNames[0] : string.Empty;
    }

    private static string ExtractModel(string requestBody) {
        var modelStart = requestBody.IndexOf("\"model\"", StringComparison.OrdinalIgnoreCase);
        if (modelStart < 0) return string.Empty;
        var colonIndex = requestBody.IndexOf(':', modelStart);
        if (colonIndex < 0) return string.Empty;
        var valueStart = requestBody.IndexOf('"', colonIndex + 1);
        if (valueStart < 0) return string.Empty;
        var valueEnd = requestBody.IndexOf('"', valueStart + 1);
        if (valueEnd < 0) return string.Empty;
        return requestBody.Substring(valueStart + 1, valueEnd - valueStart - 1);
    }

    private async Task HandleAgentRegisterAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var body = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
        var registerRequest = RelaxedJsonSerializer.Deserialize(body, HubServerJsonContext.Default.AgentRegisterRequest);

        if (registerRequest == null || registerRequest.AgentId.IsEmpty) {
            context.Response.StatusCode = 400;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "AgentId required" }).ConfigureAwait(false);
            return;
        }

        _agentRegistry.Register(registerRequest.AgentId, registerRequest.SessionId, registerRequest.Capabilities);
        _logger?.LogInformation("[AgentHubServer] Agent 注册: {AgentId}", registerRequest.AgentId);

        await WriteJsonResponseAsync(context.Response, new HubRegisterResponse { Status = "ok", AgentId = registerRequest.AgentId }).ConfigureAwait(false);
    }

    private async Task HandleAgentUnregisterAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var body = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
        var unregisterRequest = RelaxedJsonSerializer.Deserialize(body, HubServerJsonContext.Default.AgentUnregisterRequest);

        if (unregisterRequest == null || unregisterRequest.AgentId.IsEmpty) {
            context.Response.StatusCode = 400;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "AgentId required" }).ConfigureAwait(false);
            return;
        }

        _agentRegistry.Unregister(unregisterRequest.AgentId);
        _logger?.LogInformation("[AgentHubServer] Agent 注销: {AgentId}", unregisterRequest.AgentId);

        await WriteJsonResponseAsync(context.Response, new HubStatusResponse { Status = "ok" }).ConfigureAwait(false);
    }

    private async Task HandleAgentMessageAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var body = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
        var messageRequest = RelaxedJsonSerializer.Deserialize(body, HubServerJsonContext.Default.AgentMessageRequest);

        if (messageRequest == null) {
            context.Response.StatusCode = 400;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "Invalid message format" }).ConfigureAwait(false);
            return;
        }

        if (messageRequest.ToAgentId is { IsEmpty: false } targetAgentId) {
            var delivered = await _agentRegistry.DeliverMessageAsync(targetAgentId, messageRequest, cancellationToken).ConfigureAwait(false);
            await WriteJsonResponseAsync(context.Response, new HubStatusResponse { Status = delivered ? "delivered" : "agent_not_found" }).ConfigureAwait(false);
        } else {
            await _agentRegistry.BroadcastMessageAsync(messageRequest.FromAgentId, messageRequest, cancellationToken).ConfigureAwait(false);
            await WriteJsonResponseAsync(context.Response, new HubStatusResponse { Status = "broadcast" }).ConfigureAwait(false);
        }
    }

    private async Task HandleAgentRouteAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var body = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
        var routeRequest = RelaxedJsonSerializer.Deserialize(body, HubServerJsonContext.Default.AgentRouteRequest);

        if (routeRequest == null || string.IsNullOrEmpty(routeRequest.Capability)) {
            context.Response.StatusCode = 400;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "Capability required" }).ConfigureAwait(false);
            return;
        }

        var message = new AgentMessageRequest {
            FromAgentId = routeRequest.FromAgentId,
            MessageType = routeRequest.MessageType,
            Content = routeRequest.Content,
            Timestamp = DateTimeOffset.UtcNow
        };

        var targetAgentId = await _agentRegistry.RouteByCapabilityAsync(routeRequest.Capability, message, cancellationToken).ConfigureAwait(false);

        await WriteJsonResponseAsync(context.Response, new HubRouteResponse {
            Status = targetAgentId is not null ? "delivered" : "no_agent",
            AgentId = targetAgentId is not null ? AgentId.From(targetAgentId) : null
        }).ConfigureAwait(false);
    }

    private async Task HandleAgentHeartbeatAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var body = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
        var heartbeatRequest = RelaxedJsonSerializer.Deserialize(body, HubServerJsonContext.Default.AgentHeartbeatRequest);

        if (heartbeatRequest == null || heartbeatRequest.AgentId.IsEmpty) {
            context.Response.StatusCode = 400;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "AgentId required" }).ConfigureAwait(false);
            return;
        }

        var updated = _agentRegistry.UpdateHeartbeat(heartbeatRequest.AgentId);
        if (!updated) {
            context.Response.StatusCode = 404;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "Agent not found" }).ConfigureAwait(false);
            return;
        }

        await WriteJsonResponseAsync(context.Response, new HubStatusResponse { Status = "ok" }).ConfigureAwait(false);
    }

    private async Task HandleAgentMessagesSseAsync(HttpListenerContext context, string path, CancellationToken cancellationToken) {
        var agentId = path["/agent/messages/".Length..];

        if (string.IsNullOrEmpty(agentId) || !_agentRegistry.IsRegistered(AgentId.From(agentId))) {
            context.Response.StatusCode = 404;
            await WriteJsonResponseAsync(context.Response, new HubErrorResponse { Error = "Agent not found" }).ConfigureAwait(false);
            return;
        }

        context.Response.ContentType = "text/event-stream";
        context.Response.Headers["Cache-Control"] = "no-cache";
        context.Response.Headers["Connection"] = "keep-alive";

        try {
            await foreach (var message in _agentRegistry.ReceiveAsync(AgentId.From(agentId), cancellationToken).ConfigureAwait(false)) {
                var json = JsonSerializer.Serialize(message, HubServerJsonContext.Default.AgentMessageRequest);
                var sseData = $"data: {json}\n\n";
                var buffer = Encoding.UTF8.GetBytes(sseData);
                await context.Response.OutputStream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
                await context.Response.OutputStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) {
        } catch (HttpListenerException ex) {
            _logger?.LogDebug(ex, "[AgentHubServer] SSE 连接关闭");
        }

        try {
            context.Response.Close();
        } catch (ObjectDisposedException ex) {
            _logger?.LogDebug(ex, "[AgentHubServer] SSE Response 已关闭");
        }
    }

    private static async Task<string> ReadRequestBodyAsync(HttpListenerRequest request, CancellationToken cancellationToken) {
        using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteJsonResponseAsync<T>(HttpListenerResponse response, T data) where T : class {
        var json = data switch {
            HubHealthResponse h => JsonSerializer.Serialize(h, HubServerJsonContext.Default.HubHealthResponse),
            HubAgentsResponse a => JsonSerializer.Serialize(a, HubServerJsonContext.Default.HubAgentsResponse),
            HubErrorResponse e => JsonSerializer.Serialize(e, HubServerJsonContext.Default.HubErrorResponse),
            HubStatusResponse s => JsonSerializer.Serialize(s, HubServerJsonContext.Default.HubStatusResponse),
            HubRegisterResponse r => JsonSerializer.Serialize(r, HubServerJsonContext.Default.HubRegisterResponse),
            HubModelsResponse m => JsonSerializer.Serialize(m, HubServerJsonContext.Default.HubModelsResponse),
            HubConfigDefaultResponse c => JsonSerializer.Serialize(c, HubServerJsonContext.Default.HubConfigDefaultResponse),
            HubRouteResponse rt => JsonSerializer.Serialize(rt, HubServerJsonContext.Default.HubRouteResponse),
            _ => throw new InvalidOperationException($"Unsupported response type: {typeof(T).Name}")
        };
        var buffer = Encoding.UTF8.GetBytes(json);
        response.ContentType = "application/json";
        await response.OutputStream.WriteAsync(buffer).ConfigureAwait(false);
        response.Close();
    }

}
