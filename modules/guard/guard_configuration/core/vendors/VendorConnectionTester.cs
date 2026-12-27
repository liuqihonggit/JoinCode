namespace Core.Configuration;

/// <summary>连接测试请求 — 字段全部为字符串（协议 / 接入点 / 模型 / API Key）。</summary>
public sealed record VendorConnectionTestRequest {
    /// <summary>供应商标识（仅用于提示文案）。</summary>
    public string Vendor { get; init; } = string.Empty;

    /// <summary>协议字符串（openai-compatible / anthropic / azure / responses 等）。</summary>
    public string Protocol { get; init; } = string.Empty;

    /// <summary>接入点 URL。</summary>
    public string Endpoint { get; init; } = string.Empty;

    /// <summary>要使用的模型名称（可选，用于核对模型是否在返回列表中）。</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>API Key 明文（为空时由调用方先解析再传入）。</summary>
    public string ApiKey { get; init; } = string.Empty;
}

/// <summary>连接测试结果 — 分类状态 + 面向用户的中文提示 + 可选模型清单。</summary>
public sealed record VendorConnectionTestResult {
    /// <summary>是否连接成功（HTTP 2xx 且拿到预期响应）。</summary>
    public bool Success { get; init; }

    /// <summary>状态分类：ok / invalid_request / missing_api_key / unauthorized / forbidden / not_found / rate_limited / http_error / timeout / network_error。</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>HTTP 状态码（未发出请求或网络失败时为 null）。</summary>
    public int? HttpStatus { get; init; }

    /// <summary>面向用户的完整提示（含原因与下一步）。</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>从响应解析出的模型 ID 列表（无则空）。</summary>
    public IReadOnlyList<string> Models { get; init; } = [];

    /// <summary>实际请求的 URL（便于用户核对接入点路径）。</summary>
    public string TestUrl { get; init; } = string.Empty;

    /// <summary>耗时（毫秒）。</summary>
    public long ElapsedMs { get; init; }
}

/// <summary>
/// 供应商连接测试 — TUI <c>/vendor test</c> 与 GUI「测试连接」按钮共用的单一实现（ADR 0255）。
/// <para>按协议分派鉴权头并请求模型列表端点；对 401/403/404/429、超时、网络错误做面向用户的分类提示。</para>
/// </summary>
public sealed class VendorConnectionTester {
    /// <summary>HTTP 处理器工厂（默认真实网络；单测注入伪处理器）。</summary>
    public Func<HttpMessageHandler> HandlerFactory { get; set; } = () => new HttpClientHandler();

    /// <summary>单次测试超时（默认 10 秒，参数见 feature_flags/params-guard.yaml）。</summary>
    public TimeSpan Timeout { get; set; } = FeatureFlagCatalog.GetTimeSpan("VendorConnectionTester.TimeoutMs");

    /// <summary>按供应商档案测试连接（自动解析环境变量 / auth.yml 中的 API Key）。</summary>
    /// <param name="profile">供应商档案。</param>
    /// <param name="fs">文件系统。</param>
    /// <param name="paths">应用数据路径；null 取进程默认。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<VendorConnectionTestResult> TestProfileAsync(
        VendorProfile profile, IFileSystem fs, AppDataPaths? paths = null, CancellationToken cancellationToken = default) {
        var apiKey = await VendorProfileStore.ResolveApiKeyAsync(profile, fs, paths, cancellationToken).ConfigureAwait(false);
        return await TestAsync(new VendorConnectionTestRequest {
            Vendor = profile.Vendor,
            Protocol = profile.Protocol,
            Endpoint = profile.Endpoint,
            Model = profile.Model,
            ApiKey = apiKey ?? string.Empty,
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>执行一次连接测试。</summary>
    /// <param name="request">测试请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<VendorConnectionTestResult> TestAsync(VendorConnectionTestRequest request, CancellationToken cancellationToken = default) {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var vendor = string.IsNullOrWhiteSpace(request.Vendor) ? "供应商" : request.Vendor.Trim();
        var (ok, protocol, endpoint, error) = NormalizeTarget(request);
        if (!ok) return Fail("invalid_request", null, error, string.Empty, watch);

        var apiKey = (request.ApiKey ?? string.Empty).Trim();
        if (apiKey.Length == 0) {
            return Fail("missing_api_key", null,
                $"缺少 API Key：请先保存 {vendor} 的 API Key（或设置对应环境变量）再测试连接。", string.Empty, watch);
        }
        return await SendAsync(vendor, protocol, endpoint, request.Model, apiKey, watch, cancellationToken).ConfigureAwait(false);
    }

    private static (bool Ok, ProtocolKind Protocol, string Endpoint, string Error) NormalizeTarget(VendorConnectionTestRequest request) {
        try {
            var protocolValue = VendorProfileRules.NormalizeProtocol(request.Protocol);
            var protocol = ProtocolKindExtensions.FromValue(protocolValue) ?? ProtocolKind.OpenAiCompatible;
            var endpoint = VendorProfileRules.NormalizeEndpoint(request.Endpoint);
            return (true, protocol, endpoint, string.Empty);
        } catch (VendorValidationException ex) {
            return (false, ProtocolKind.OpenAiCompatible, string.Empty, ex.Message);
        }
    }

    private async Task<VendorConnectionTestResult> SendAsync(
        string vendor, ProtocolKind protocol, string endpoint, string? model, string apiKey,
        System.Diagnostics.Stopwatch watch, CancellationToken cancellationToken) {
        var url = BuildModelsUrl(endpoint, protocol);
        try {
            using var client = new HttpClient(HandlerFactory(), disposeHandler: true) {
                Timeout = System.Threading.Timeout.InfiniteTimeSpan,
            };
            using var requestMessage = BuildRequest(url, protocol, apiKey);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(Timeout);
            using var response = await client.SendAsync(requestMessage, timeoutCts.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            watch.Stop();

            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode) {
                return FromHttpError(status, response.ReasonPhrase ?? string.Empty, body, url, watch);
            }
            return SuccessResult(vendor, status, body, model, url, watch.ElapsedMilliseconds);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            watch.Stop();
            return Fail("timeout", null,
                $"连接超时（{Timeout.TotalSeconds:0} 秒）：请检查网络、代理设置或接入点地址（{url}）。", url, watch);
        } catch (HttpRequestException ex) {
            watch.Stop();
            return Fail("network_error", null,
                $"无法连接到接入点：{ex.Message}。请检查地址拼写与网络（{url}）。", url, watch);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            watch.Stop();
            return Fail("network_error", null,
                $"连接测试失败：{ex.Message}。请检查接入点与协议设置（{url}）。", url, watch);
        }
    }

    private static VendorConnectionTestResult SuccessResult(
        string vendor, int status, string body, string? model, string url, long elapsed) {
        var models = ParseModelIds(body);
        if (models is null) {
            return new VendorConnectionTestResult {
                Success = true,
                Status = "ok",
                HttpStatus = status,
                TestUrl = url,
                ElapsedMs = elapsed,
                Message = $"连接成功（HTTP {status}）：{vendor} 接入点可达，但响应不是标准模型列表，未能核对模型名称；请确认接入点路径是否正确。",
            };
        }

        var sample = models.Take(3).ToArray();
        var message = models.Count > 0
            ? $"连接成功（HTTP {status}）：{vendor} 可达，发现 {models.Count} 个模型（如 {string.Join("、", sample)}）。"
            : $"连接成功（HTTP {status}）：{vendor} 接入点与 API Key 有效（模型列表为空）。";
        var requestedModel = (model ?? string.Empty).Trim();
        if (models.Count > 0 && requestedModel.Length > 0
            && !models.Contains(requestedModel, StringComparer.OrdinalIgnoreCase)) {
            message += $" 注意：模型 {requestedModel} 不在返回的模型列表中，请核对模型名称。";
        }
        return new VendorConnectionTestResult {
            Success = true,
            Status = "ok",
            HttpStatus = status,
            Models = models,
            TestUrl = url,
            ElapsedMs = elapsed,
            Message = message,
        };
    }

    private static VendorConnectionTestResult FromHttpError(int status, string reason, string body, string url, System.Diagnostics.Stopwatch watch) {
        watch.Stop();
        var elapsed = watch.ElapsedMilliseconds;
        var snippet = Snippet(body);
        var suffix = snippet.Length > 0 ? $" 响应片段：{snippet}" : string.Empty;
        return status switch {
            401 => Failure("unauthorized", status, url, elapsed,
                $"认证失败（HTTP 401）：API Key 无效或已过期，请重新从供应商控制台复制（注意不要带多余空格）。{suffix}"),
            403 => Failure("forbidden", status, url, elapsed,
                $"无权限（HTTP 403）：API Key 有效但无权访问此接入点或模型列表，请检查账号权限与接入点区域。{suffix}"),
            404 => Failure("not_found", status, url, elapsed,
                $"接口不存在（HTTP 404）：请检查接入点是否包含正确版本路径（如 https://api.example.com/v1），测试地址：{url}。{suffix}"),
            429 => Failure("rate_limited", status, url, elapsed,
                $"请求被限流（HTTP 429）：接入点与 Key 基本可达，但当前请求过于频繁或额度不足，请稍后重试。{suffix}"),
            _ => Failure("http_error", status, url, elapsed,
                $"接入点返回 HTTP {status}（{reason}）：请核对接入点与 API Key。{suffix}"),
        };
    }

    private static VendorConnectionTestResult Failure(string status, int statusCode, string url, long elapsed, string message)
        => new() { Success = false, Status = status, HttpStatus = statusCode, TestUrl = url, ElapsedMs = elapsed, Message = message };

    private static VendorConnectionTestResult Fail(string status, int? httpStatus, string message, string url, System.Diagnostics.Stopwatch watch) {
        watch.Stop();
        return new VendorConnectionTestResult {
            Success = false,
            Status = status,
            HttpStatus = httpStatus,
            Message = message,
            TestUrl = url,
            ElapsedMs = watch.ElapsedMilliseconds,
        };
    }

    /// <summary>模型列表端点：基地址已含版本段（/v1、/v4 等）时直接拼 /models，否则补 /v1/models。</summary>
    /// <param name="endpoint">已校验的接入点。</param>
    /// <param name="protocol">协议类型。</param>
    internal static string BuildModelsUrl(string endpoint, ProtocolKind protocol) {
        var baseUrl = endpoint.TrimEnd('/');
        const string chatSuffix = "/chat/completions";
        if (baseUrl.EndsWith(chatSuffix, StringComparison.OrdinalIgnoreCase)) {
            baseUrl = baseUrl[..^chatSuffix.Length];
        }
        if (protocol == ProtocolKind.Azure) {
            return baseUrl.Contains("/openai/models", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : $"{baseUrl}/openai/models?api-version=2024-02-01";
        }
        var lastSegment = baseUrl[(baseUrl.LastIndexOf('/') + 1)..];
        return lastSegment.Length > 1 && lastSegment[0] == 'v' && lastSegment[1..].All(char.IsAsciiDigit)
            ? $"{baseUrl}/models"
            : $"{baseUrl}/v1/models";
    }

    private static HttpRequestMessage BuildRequest(string url, ProtocolKind protocol, string apiKey) {
        var requestMessage = new HttpRequestMessage(HttpMethod.Get, url);
        switch (protocol) {
            case ProtocolKind.Anthropic:
                requestMessage.Headers.TryAddWithoutValidation("x-api-key", apiKey);
                requestMessage.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                break;
            case ProtocolKind.Azure:
                requestMessage.Headers.TryAddWithoutValidation("api-key", apiKey);
                break;
            default:
                requestMessage.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
                break;
        }
        return requestMessage;
    }

    /// <summary>解析模型列表响应（兼容 OpenAI/Anthropic 的 data[].id 形状）；非标准 JSON 返回 null。</summary>
    private static List<string>? ParseModelIds(string body) {
        try {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array) {
                return null;
            }
            var models = new List<string>();
            foreach (var item in data.EnumerateArray()) {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("id", out var id)
                    && id.ValueKind == JsonValueKind.String
                    && id.GetString() is { Length: > 0 } value) {
                    models.Add(value);
                }
            }
            return models;
        } catch (JsonException) {
            return null;
        }
    }

    private static string Snippet(string body) {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        var oneLine = string.Join(' ', body.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return oneLine.Length <= 160 ? oneLine : oneLine[..160] + "…";
    }
}
