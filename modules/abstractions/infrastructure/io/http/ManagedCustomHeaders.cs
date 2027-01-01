namespace Infrastructure.Http;

/// <summary>
/// 企业托管动态请求头辅助 — 对齐 Claude Code 2.1.341 managed settings <c>customHeadersHelper</c>：
/// 每次 LLM 请求前执行托管策略指定的命令，把 stdout 的 JSON 对象（键值均为字符串）作为额外 HTTP 请求头注入。
/// <para>门控在配置投影层（<c>ManagedPolicyResolver</c>）：只有总开关与子开关均开启且 managed-settings 配置了
/// <c>customHeadersHelper</c> 时，<c>ProviderConfig.CustomHeadersHelper</c> 才非空；本类只负责执行与解析。</para>
/// <para>失败降级：命令超时、非零退出、stdout 非合法 JSON 或空对象时记录告警并返回 null，不阻断主请求。</para>
/// </summary>
public static class ManagedCustomHeaders {
    /// <summary>执行辅助命令并解析动态请求头 — helper 为空时直接返回 null。</summary>
    /// <param name="helper">托管策略中的命令字符串。</param>
    /// <param name="logger">日志器（可选）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="processService">进程服务（可选；默认使用物理进程实现，供测试注入替身）。</param>
    /// <returns>请求头字典；失败或空结果返回 null。</returns>
    public static async Task<IReadOnlyDictionary<string, string>?> GetAsync(
        string? helper,
        ILogger? logger = null,
        CancellationToken cancellationToken = default,
        global::JoinCode.Abstractions.Interfaces.IProcessService? processService = null) {
        if (string.IsNullOrWhiteSpace(helper)) {
            return null;
        }

        try {
            var effectiveProcessService = processService ?? global::IO.ProcessService.ProcessServiceFactory.Create();
            var timeout = FeatureFlagCatalog.GetTimeSpan("ManagedCustomHeaders.TimeoutMs");
            var options = new ProcessOptions {
                FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh",
                // Windows 下走原始 Arguments + /s：ArgumentList 会把命令里的引号转义成 \"，
                // cmd echo 出来就变成非法 JSON；保留原命令串让 cmd /s /c 自己剥离外层引号。
                Arguments = OperatingSystem.IsWindows() ? $"/d /s /c \"{helper}\"" : string.Empty,
                ArgumentList = OperatingSystem.IsWindows() ? [] : ["-c", helper],
                TimeoutMs = (int)timeout.TotalMilliseconds,
                SkipArgumentValidation = true,
            };

            var result = await effectiveProcessService.ExecuteAsync(options, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(result.StandardError)) {
                logger?.LogDebug("managed customHeadersHelper stderr: {Stderr}", result.StandardError);
            }

            if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput)) {
                logger?.LogWarning("managed customHeadersHelper 执行失败: ExitCode={ExitCode}", result.ExitCode);
                return null;
            }

            var headers = Parse(result.StandardOutput);
            if (headers is null || headers.Count == 0) {
                logger?.LogWarning("managed customHeadersHelper 返回空或无效 JSON");
                return null;
            }

            logger?.LogDebug("managed customHeadersHelper 注入 {Count} 个动态请求头", headers.Count);
            return headers;
        } catch (OperationCanceledException) {
            logger?.LogWarning("managed customHeadersHelper 执行超时或已取消");
            return null;
        } catch (Exception ex) {
            logger?.LogError(ex, "managed customHeadersHelper 执行失败");
            return null;
        }
    }

    /// <summary>解析 helper 的 stdout JSON — 只接受字符串值，忽略空键或非字符串值。</summary>
    /// <param name="output">stdout 文本。</param>
    /// <returns>请求头字典；非合法 JSON 对象时返回 null。</returns>
    public static Dictionary<string, string>? Parse(string? output) {
        if (string.IsNullOrWhiteSpace(output)) {
            return null;
        }

        try {
            using var doc = JsonDocument.Parse(output.Trim());
            if (doc.RootElement.ValueKind != JsonValueKind.Object) {
                return null;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in doc.RootElement.EnumerateObject()) {
                if (string.IsNullOrWhiteSpace(property.Name) || property.Value.ValueKind != JsonValueKind.String) {
                    continue;
                }

                headers[property.Name.Trim()] = property.Value.GetString() ?? string.Empty;
            }

            return headers.Count == 0 ? null : headers;
        } catch (JsonException) {
            return null;
        }
    }

    /// <summary>把动态请求头写入单次 HTTP 请求 — 不修改共享 HttpClient 的默认头，每次请求独立生效。</summary>
    /// <param name="request">目标请求。</param>
    /// <param name="headers">动态请求头（null 时不做任何事）。</param>
    public static void Apply(HttpRequestMessage request, IReadOnlyDictionary<string, string>? headers) {
        ArgumentNullException.ThrowIfNull(request);
        if (headers is null) {
            return;
        }

        foreach (var (name, value) in headers) {
            if (!request.Headers.TryAddWithoutValidation(name, value) && request.Content is not null) {
                request.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }
    }
}
