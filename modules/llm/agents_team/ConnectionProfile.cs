namespace Core.Agents.Coordinator;

/// <summary>
/// 连接画像零件（DSG061 / ADR 0204）— 把成员的 <see cref="ModelRef"/> 投影成 <see cref="ProviderConfig"/>，
/// 交给 <c>IQueryServiceFactory.Create</c> 生成该成员专属的查询服务。
/// <para>
/// 零 IO 纯逻辑（ADR 0186）：环境变量通过方法的 apiKeyResolver 参数注入，
/// 本类不直接读 Environment，可确定性单测。密钥只经 resolver 取环境变量名对应的值，绝不落明文到配置。
/// </para>
/// </summary>
public static class ConnectionProfile {
    /// <summary>投影结果 — 具名 record 承载双出口（JCC10011：公开签名禁元组）。</summary>
    public sealed record Projection {
        /// <summary>是否投影成功。</summary>
        public bool Success { get; init; }
        /// <summary>成功时的 ProviderConfig。</summary>
        public ProviderConfig? Config { get; init; }
        /// <summary>失败原因（成功时为空串）。</summary>
        public string? Error { get; init; }
    }

    /// <summary>
    /// 校验并投影成员模型画像。
    /// </summary>
    /// <param name="modelRef">成员模型画像；null 表示沿用全局配置（此处按无画像返回失败，由调用方决定是否回落）。</param>
    /// <param name="apiKeyResolver">环境变量名 → 密钥值（注入以便单测；真实调用传 Environment.GetEnvironmentVariable）。未设置时返回 null 或空串均按空串处理。</param>
    /// <returns>投影结果，失败时 Error 带错误诱导四要素（为什么/什么触发/在哪修/怎么修）。</returns>
    public static Projection Project(
        ModelRef? modelRef,
        Func<string, string?> apiKeyResolver) {
        if (modelRef is null) {
            return Failed("成员未配置模型画像（ModelRef）。请在 meeting.json 的该成员项填 model/provider/api_key_env，或不填以沿用全局配置。");
        }
        if (string.IsNullOrWhiteSpace(modelRef.Provider)) {
            return Failed("成员模型画像缺少 provider。请在 meeting.json 该成员项填 provider（如 openai-compatible），取值须命中 llm-providers 契约的已启用节点。");
        }
        if (string.IsNullOrWhiteSpace(modelRef.ModelId)) {
            return Failed("成员模型画像缺少 model。请在 meeting.json 该成员项填 model（如 deepseek-chat）。");
        }
        if (string.IsNullOrWhiteSpace(modelRef.ApiKeyEnv)) {
            return Failed("成员模型画像缺少 api_key_env。请填一个环境变量名（只存名字，不存密钥明文）；免校验的反向代理可让其值为空串。");
        }
        if (modelRef.Endpoint is { } endpoint && !IsValidEndpoint(endpoint)) {
            return Failed($"成员模型画像的 endpoint 非法（{endpoint}）。请填 http(s)://host[:port]/path 形式的完整 URL，端口可任意（支持反向代理）。");
        }

        var apiKey = apiKeyResolver(modelRef.ApiKeyEnv) ?? string.Empty;
        var config = new ProviderConfig {
            Vendor = modelRef.Provider,
            Protocol = modelRef.Provider,
            ModelId = modelRef.ModelId,
            Endpoint = string.IsNullOrWhiteSpace(modelRef.Endpoint) ? null : modelRef.Endpoint,
            ApiKey = apiKey,
        };
        return new Projection { Success = true, Config = config };
    }

    /// <summary>endpoint 必须是合法 http(s) 绝对 URL；端口任意（含反向代理 :8001 等）。</summary>
    public static bool IsValidEndpoint(string value) {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
               && !string.IsNullOrWhiteSpace(uri.Host);
    }

    private static Projection Failed(string error) => new() { Success = false, Error = error };
}
