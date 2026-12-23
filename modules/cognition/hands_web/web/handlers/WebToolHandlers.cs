


namespace Tools.Handlers;

/// <summary>
/// Web 工具处理器 — 提供 WebFetch、WebToMarkdown、WebSearch 三种工具，
/// 对齐 TS 版 web_fetch/web_to_markdown/web_search 工具实现。
/// </summary>
[McpToolDispatch(ToolCategory.Web)]
public class WebToolHandlers {
    private readonly IWebService _webService;
    private readonly JoinCode.Abstractions.LLM.IQueryService? _queryService;
    private readonly ITelemetryService? _telemetryService;
    private readonly ProviderConfig? _providerConfig;

    /// <summary>
    /// 初始化 <see cref="WebToolHandlers"/> 实例。
    /// </summary>
    /// <param name="webService">Web 服务，用于执行抓取与搜索。</param>
    /// <param name="queryService">可选的查询服务，用于 WebFetch 二级 LLM 调用。</param>
    /// <param name="telemetryService">可选的遥测服务，用于记录 Web 操作指标。</param>
    /// <param name="providerConfig">可选的供应商配置，用于获取快速模型 ID。</param>
    public WebToolHandlers(
        IWebService webService,
        JoinCode.Abstractions.LLM.IQueryService? queryService = null,
        ITelemetryService? telemetryService = null,
        ProviderConfig? providerConfig = null) {
        _webService = webService ?? throw new ArgumentNullException(nameof(webService));
        _queryService = queryService;
        _telemetryService = telemetryService;
        _providerConfig = providerConfig;
    }

    /// <summary>
    /// 异步抓取指定 URL 内容，并使用 AI 模型按提示词提取信息。
    /// </summary>
    /// <param name="url">待抓取的 URL。</param>
    /// <param name="prompt">描述从页面提取何种信息的提示词。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含提取结果与诊断信息的工具结果。</returns>
    [McpTool(WebToolNameEnumConstants.WebFetch, "Fetch web content from a URL and process with AI model", "web", ConcurrencySafe = true)]
    public async Task<ToolResult> WebFetchAsync(
        [McpToolParameter("URL to fetch")] string url,
        [McpToolParameter("Prompt describing what information to extract from the page")] string prompt,
        CancellationToken cancellationToken = default) {
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(url, "url"),
            ValidationHelper.ValidateRequired(prompt, "prompt"),
            ValidationHelper.ValidateStringLength(url, 2048, "URL"));
        if (validationError != null) {
            var diag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        // 域名级权限检查已移入全局权限链路 PermissionChecker.CheckWebFetchPermission
        // 对齐 TS 版: checkPermissions 返回 behavior:'ask' 时由全局权限系统弹出确认框

        var result = await _webService.FetchAsync(url, cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            return BuildFetchFailureResult(url, result);
        }

        if (result.RedirectUrl != null) {
            return BuildFetchRedirectResult(prompt, result);
        }

        return await BuildFetchSuccessResultAsync(prompt, url, result, cancellationToken).ConfigureAwait(false);
    }

    private ToolResult BuildFetchFailureResult(string url, WebFetchResult result) {
        RecordWebMetrics("fetch", "failed");
        var errorMsg = result.ErrorMessage ?? "Failed to fetch web content";
        errorMsg += $"\n[诊断] URL: {url}, HTTP 状态码: {result.StatusCode}";
        var details = BuildFetchFailureDetails(url, result.StatusCode, result.FailureKind, result.ProviderName);
        var suggestions = BuildFetchFailureSuggestions(result.FailureKind);
        return ToolResultBuilder.Error()
            .WithText(errorMsg)
            .WithDiagnostic(ToolDiagnostic.Create("FetchFailed", errorMsg, details, suggestions))
            .WithEntityMetadata(EntityMetadataEntry.Int("http_status_code", result.StatusCode))
            .Build();
    }

    private static List<DiagnosticDetail> BuildFetchFailureDetails(
        string url,
        int statusCode,
        WebFetchFailureKind failureKind,
        string? providerName) {
        var details = new List<DiagnosticDetail> {
            new("url", url),
            new("statusCode", statusCode.ToString())
        };
        if (providerName is not null) {
            details.Add(new DiagnosticDetail("provider", providerName));
        }
        if (failureKind != WebFetchFailureKind.None) {
            details.Add(new DiagnosticDetail("failure_kind", failureKind.ToString()));
        }
        return details;
    }

    private static string[] BuildFetchFailureSuggestions(WebFetchFailureKind failureKind)
        => failureKind == WebFetchFailureKind.PolicyBlocked
            ? ["目标被安全策略拒绝，不要尝试绕过；请改用其他来源或向用户说明。"]
            : ["检查 URL 是否正确", "检查网络是否可用", "检查目标服务器是否正常"];

    private ToolResult BuildFetchRedirectResult(string prompt, WebFetchResult result) {
        var statusText = result.RedirectStatusCode switch {
            301 => "Moved Permanently",
            308 => "Permanent Redirect",
            307 => "Temporary Redirect",
            _ => "Found"
        };

        var redirectMessage = $"REDIRECT DETECTED: The URL redirects to a different host.\n\nOriginal URL: {result.Url}\nRedirect URL: {result.RedirectUrl}\nStatus: {result.RedirectStatusCode} {statusText}\n\nTo complete your request, I need to fetch content from the redirected URL. Please use WebFetch again with these parameters:\n- url: \"{result.RedirectUrl}\"\n- prompt: \"{prompt}\"";

        RecordWebMetrics("fetch", "redirect");
        return ToolResultBuilder.Success()
            .WithText(redirectMessage)
            .WithEntityMetadata(EntityMetadataEntry.Int("http_status_code", result.RedirectStatusCode))
            .Build();
    }

    private async Task<ToolResult> BuildFetchSuccessResultAsync(
        string prompt,
        string url,
        WebFetchResult result,
        CancellationToken cancellationToken) {
        var markdownContent = result.Content ?? string.Empty;

        string processedResult;
        var isPreapproved = IsPreapprovedUrl(url);
        if (isPreapproved
            && (result.ContentType?.Contains("text/markdown", StringComparison.OrdinalIgnoreCase) ?? false)
            && markdownContent.Length < 100_000) {
            processedResult = markdownContent;
        } else {
            processedResult = await ApplyPromptToMarkdownAsync(
                prompt, markdownContent, url, cancellationToken).ConfigureAwait(false);
        }

        RecordWebMetrics("fetch", "ok", result.Bytes);

        // 对齐TS版: 二进制内容持久化路径提示
        // TS: [Binary content (contentType, size) also saved to path]
        var finalResult = processedResult;
        if (result.PersistedPath is not null) {
            var sizeStr = ContentReplacementConstants.FormatFileSize(result.PersistedSize);
            finalResult += $"\n\n[Binary content ({result.ContentType}, {sizeStr}) also saved to {result.PersistedPath}]";
        }

        var wrappedResult = XmlTag.Wrap("web_content", $"\n{finalResult}\n",
            ("url", url), ("status", result.StatusCode.ToString()));

        return ToolResultBuilder.Success()
            .WithText(wrappedResult)
            .WithEntityMetadata(EntityMetadataEntry.Int("http_status_code", result.StatusCode))
            .WithEntityMetadata(EntityMetadataEntry.Long("content_length", result.Bytes))
            .Build();
    }

    /// <summary>
    /// 异步抓取指定 URL 并将其 HTML 内容转换为 Markdown 格式。
    /// </summary>
    /// <param name="url">待抓取并转换的 URL。</param>
    /// <param name="max_length">输出最大字符数，默认 100000。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含 Markdown 内容与诊断信息的工具结果。</returns>
    [McpTool(WebToolNameEnumConstants.WebToMarkdown, "Fetch a URL and convert its HTML content to Markdown format", "web", ConcurrencySafe = true)]
    public async Task<ToolResult> WebToMarkdownAsync(
        [McpToolParameter("URL to fetch and convert to Markdown")] string url,
        [McpToolParameter("Maximum length of the output in characters, default 100000", Required = false, DefaultValue = "100000")] int? max_length = null,
        CancellationToken cancellationToken = default) {
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(url, "url"),
            ValidationHelper.ValidateStringLength(url, 2048, "URL"),
            ValidationHelper.ValidateRange(max_length, 1, int.MaxValue, "max_length"));
        if (validationError != null) {
            var diag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _webService.FetchAsync(url, cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            RecordWebMetrics("to_markdown", "failed");
            var diag = BuildFetchFailedDiagnostic(url, result.StatusCode, result.ErrorMessage, result.FailureKind, result.ProviderName);
            return ToolResultBuilder.Error()
                .WithText(diag.FormattedMessage)
                .WithDiagnostic(diag)
                .WithEntityMetadata(EntityMetadataEntry.Int("http_status_code", result.StatusCode))
                .Build();
        }

        if (result.RedirectUrl != null) {
            RecordWebMetrics("to_markdown", "redirect");
            var diag = BuildRedirectDiagnostic(url, result.RedirectUrl, result.RedirectStatusCode);
            return ToolResultBuilder.Error()
                .WithText(diag.FormattedMessage)
                .WithDiagnostic(diag)
                .WithEntityMetadata(EntityMetadataEntry.Int("http_status_code", result.RedirectStatusCode))
                .Build();
        }

        var markdownContent = result.Content ?? string.Empty;
        var maxLength = max_length ?? 100_000;

        if (markdownContent.Length > maxLength) {
            markdownContent = markdownContent[..maxLength] + "\n\n[Content truncated due to length...]";
        }

        RecordWebMetrics("to_markdown", "ok", result.Bytes);
        var wrappedMarkdown = XmlTag.Wrap("web_content", $"\n{markdownContent}\n",
            ("url", url), ("status", result.StatusCode.ToString()));
        return ToolResultBuilder.Success()
            .WithText(wrappedMarkdown)
            .WithEntityMetadata(EntityMetadataEntry.Int("http_status_code", result.StatusCode))
            .WithEntityMetadata(EntityMetadataEntry.Long("content_length", result.Bytes))
            .Build();
    }

    /// <summary>
    /// 异步执行 Web 搜索，返回匹配查询的链接列表。
    /// </summary>
    /// <param name="query">搜索查询字符串。</param>
    /// <param name="allowed_domains">可选的允许域名白名单。</param>
    /// <param name="blocked_domains">可选的屏蔽域名黑名单。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含搜索结果链接列表与诊断信息的工具结果。</returns>
    [McpTool(WebToolNameEnumConstants.WebSearch, "Search the web for up-to-date information", "web", ConcurrencySafe = true)]
    public async Task<ToolResult> WebSearchAsync(
        [McpToolParameter("Search query")] string query,
        [McpToolParameter("Only include results from these domains", Required = false)] string[]? allowed_domains = null,
        [McpToolParameter("Exclude results from these domains", Required = false)] string[]? blocked_domains = null,
        CancellationToken cancellationToken = default) {
        var validationError = ValidationHelper.CombineErrors(
            ValidationHelper.ValidateRequired(query, "query"),
            ValidationHelper.ValidateStringLength(query, 500, "search query"));
        if (validationError != null) {
            var diag = BuildValidationErrorDiagnostic(validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _webService.SearchAsync(
            query,
            allowedDomains: allowed_domains,
            blockedDomains: blocked_domains,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            RecordWebMetrics("search", "failed");
            var errorMsg = result.ErrorMessage ?? "Search failed";
            errorMsg += $"\n[诊断] query: \"{query}\"";
            return ToolResultBuilder.Error()
                .WithText(errorMsg)
                .WithDiagnostic(ToolDiagnostic.Create("SearchFailed", errorMsg,
                    [new DiagnosticDetail("query", query)],
                    ["检查查询词是否有效、网络是否可用。"]))
                .Build();
        }

        var response = new StringBuilder();
        response.AppendLine($"<web_search_results query=\"{XmlTag.EscapeAttribute(query)}\">");

        // 对齐 TS 版 mapToolResultToToolResultBlockParam 格式
        if (result.Results.Count > 0) {
            response.AppendLine("Links:");
            for (var i = 0; i < result.Results.Count; i++) {
                var item = result.Results[i];
                response.AppendLine($"{i + 1}. [{item.Title}]({item.Url})");

                if (!string.IsNullOrEmpty(item.Snippet)) {
                    response.AppendLine($"   Snippet: {item.Snippet}");
                }
            }
        } else {
            // 对齐 TS 版: 无搜索结果时输出 "No links found."
            response.AppendLine("No links found.");
        }

        response.AppendLine("</web_search_results>");

        if (result.DurationSeconds > 0) {
            response.AppendLine();
            response.AppendLine($"<search_metadata>Search completed in {result.DurationSeconds:F1}s</search_metadata>");
        }

        // 对齐 TS 版: 强制提醒包含来源 — 系统指令放在数据标签之外
        response.AppendLine();
        response.AppendLine("REMINDER: You MUST include the sources above in your response using markdown hyperlinks: [Title](URL)");

        RecordWebMetrics("search", "ok", result.Results.Count);
        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    private async Task<string> ApplyPromptToMarkdownAsync(
        string prompt,
        string markdownContent,
        string url,
        CancellationToken cancellationToken) {
        if (_queryService == null) {
            return markdownContent.Length > 5000
                ? markdownContent[..5000] + "\n\n[Content truncated — LLM processing unavailable]"
                : markdownContent;
        }

        var truncatedContent = markdownContent.Length > 100_000
            ? markdownContent[..100_000] + "\n\n[Content truncated due to length...]"
            : markdownContent;

        var isPreapprovedDomain = IsPreapprovedUrl(url);
        var modelPrompt = WebFetchToolPrompt.MakeSecondaryModelPrompt(
            truncatedContent, prompt, isPreapprovedDomain);

        var chatHistory = new MessageList();
        chatHistory.AddUserMessage(modelPrompt);

        // 对齐 TS 版 queryHaiku — 使用快速模型处理 WebFetch 的二级调用
        var fastModelId = _providerConfig?.Definition?.DefaultFastModelId;
        var options = new ChatOptions {
            Temperature = 0,
            MaxTokens = 4096,
            FastMode = !string.IsNullOrEmpty(fastModelId),
            FastModelId = fastModelId
        };

        try {
            var results = await _queryService.GetApiMessageContentsAsync(
                chatHistory,
                options,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var responseText = results.FirstOrDefault()?.Content;
            return !string.IsNullOrEmpty(responseText) ? responseText : "No response from model";
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return markdownContent.Length > 5000
                ? markdownContent[..5000] + $"\n\n[LLM processing failed: [{ex.GetType().Name}] {ex.Message}]"
                : markdownContent;
        }
    }

    private static bool IsPreapprovedUrl(string url) {
        return PreapprovedDomains.IsPreapprovedUrl(url);
    }

    private void RecordWebMetrics(string operation, string result, int size = 0) {
        ToolTelemetryHelper.RecordToolCount(_telemetryService, "web.operation.count", operation, result);
        if (size > 0) ToolTelemetryHelper.RecordToolHistogram(_telemetryService, "web.operation.size", size, new Dictionary<string, string> { ["operation"] = operation }, "bytes", "Web operation response size");
    }

    internal static ToolDiagnostic BuildValidationErrorDiagnostic(string validationError) =>
        ToolDiagnostic.Create(
            reason: "参数验证失败",
            formattedMessage: validationError,
            details: [new DiagnosticDetail("validation_error", validationError)]);

    internal static ToolDiagnostic BuildFetchFailedDiagnostic(
        string url,
        int statusCode,
        string? errorMessage,
        WebFetchFailureKind failureKind = WebFetchFailureKind.None,
        string? providerName = null) {
        var details = BuildFetchFailureDetails(url, statusCode, failureKind, providerName);
        var suggestions = BuildFetchFailureSuggestions(failureKind);
        return ToolDiagnostic.Create(
            reason: "FetchFailed",
            formattedMessage: errorMessage ?? "Failed to fetch web content",
            details: details,
            suggestions: suggestions);
    }

    internal static ToolDiagnostic BuildRedirectDiagnostic(string originalUrl, string redirectUrl, int redirectStatusCode) =>
        ToolDiagnostic.Create(
            reason: "重定向",
            formattedMessage: $"URL redirects to {redirectUrl} (status {redirectStatusCode}). Please use the redirect URL directly.",
            details:
            [
                new DiagnosticDetail("original_url", originalUrl),
                new DiagnosticDetail("redirect_url", redirectUrl),
                new DiagnosticDetail("status_code", redirectStatusCode.ToString())
            ],
            suggestions: [$"使用重定向 URL 重新请求: {redirectUrl}"]);
}