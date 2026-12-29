namespace JoinCode.Cli.Output;

/// <summary>
/// CLI 错误码注册表 — 集中定义所有结构化错误码
/// 命名规范: CATEGORY_SPECIFIC_ERROR（大写+下划线）
/// <para>📌 后续开发者: 新增错误类型时,</para>
/// <para>1. 在此添加工厂方法返回 CliStructuredError</para>
/// <para>2. 调用方用 .ToRustStyleString() 渲染为 Rust 风格位置指示错误</para>
/// <para>3. 禁止新建独立错误格式化器 — ToRustStyleString 是统一渲染入口</para>
/// </summary>
public static class CliErrorCatalog {
    // ── 认证类 (AUTH_) ──

    /// <summary>API Key 缺失 — 首选 /login；文件路径取自 AppDataConstants，避免提示与真实文件名漂移（auth.yml，非 auth.json）</summary>
    /// <param name="provider">供应商标识，缺省时提示用占位符</param>
    /// <param name="envVar">该供应商真实的环境变量名（取自 IProviderDefinition.ApiKeyEnvironmentVariable），缺省时举例 OPENAI_API_KEY</param>
    public static CliStructuredError AuthApiKeyMissing(string? provider = null, string? envVar = null) =>
        new("AUTH_API_KEY_MISSING",
            $"API Key 缺失{(provider is not null ? $"（供应商: {provider}）" : "")}",
            $"请运行 /login {provider ?? "<provider>"}，或设置环境变量 {envVar ?? "OPENAI_API_KEY"}，或写入 {AppDataConstants.Paths.AuthFilePath}",
            retryable: false);

    /// <summary>API Key 无效或过期</summary>
    public static CliStructuredError AuthApiKeyInvalid(string provider) =>
        new("AUTH_API_KEY_INVALID",
            $"API Key 无效或已过期（供应商: {provider}）",
            "请检查 API Key 是否正确，或重新生成",
            retryable: false);

    /// <summary>OAuth Token 过期</summary>
    public static CliStructuredError AuthTokenExpired() =>
        new("AUTH_TOKEN_EXPIRED",
            "OAuth Token 已过期",
            "请运行 /login 重新认证",
            retryable: false);

    // ── 配置类 (CONFIG_) ──

    /// <summary>配置文件缺失</summary>
    public static CliStructuredError ConfigFileMissing(string path) =>
        new("CONFIG_FILE_MISSING",
            $"配置文件不存在: {path}",
            "请运行 jcc 首次启动自动生成，或手动创建配置文件",
            retryable: false);

    /// <summary>配置项无效</summary>
    /// <summary>配置无效 — 异常消息已自带上下文时使用，不再二次拼配置项</summary>
    public static CliStructuredError ConfigInvalid(string message, string? hint = null) =>
        new("CONFIG_INVALID_VALUE",
            message,
            hint ?? "请检查配置文件或环境变量",
            retryable: false);

    /// <summary>配置项取值无效</summary>
    public static CliStructuredError ConfigInvalidValue(string key, string value, string? hint = null) =>
        ConfigInvalid($"配置项 '{key}' 的值无效: {value}", hint);

    /// <summary>模型不可用</summary>
    public static CliStructuredError ConfigModelUnavailable(string modelId) =>
        new("CONFIG_MODEL_UNAVAILABLE",
            $"模型 '{modelId}' 不可用",
            "请检查模型 ID 是否正确，或在 settings.json 中配置可用模型",
            retryable: false);

    // ── 网络类 (NET_) ──

    /// <summary>API 端点不可达</summary>
    public static CliStructuredError NetEndpointUnreachable(string endpoint) =>
        new("NET_ENDPOINT_UNREACHABLE",
            $"API 端点不可达: {endpoint}",
            "请检查网络连接和端点 URL 是否正确",
            retryable: true);

    /// <summary>请求超时</summary>
    public static CliStructuredError NetTimeout(string? detail = null) =>
        new("NET_TIMEOUT",
            $"请求超时{(detail is not null ? $": {detail}" : "")}",
            "请检查网络连接，或增加 JCC_API_TIMEOUT_MS 环境变量的值",
            retryable: true);

    /// <summary>速率限制</summary>
    public static CliStructuredError NetRateLimited(int? retryAfterSeconds = null) =>
        new("NET_RATE_LIMITED",
            "API 请求被速率限制",
            retryAfterSeconds is not null
                ? $"请等待 {retryAfterSeconds} 秒后重试"
                : "请稍后重试，或降低请求频率",
            retryable: true);

    // ── 资源类 (RESOURCE_) ──

    /// <summary>资源未找到</summary>
    public static CliStructuredError ResourceNotFound(string resourceType, string identifier) =>
        new("RESOURCE_NOT_FOUND",
            $"{resourceType} '{identifier}' 未找到",
            "请检查标识符是否正确",
            retryable: false);

    /// <summary>会话不存在</summary>
    public static CliStructuredError ResourceSessionNotFound(SessionId sessionId) =>
        new("RESOURCE_SESSION_NOT_FOUND",
            $"会话 '{sessionId}' 不存在",
            "在 jcc 交互界面输入 /session list 查看可恢复会话",
            retryable: false);

    // ── 超时类 (TIMEOUT_) ──

    /// <summary>--await 诊断超时强制退出 — Bug 10 修复：JSON 模式下超时也输出结构化错误信封</summary>
    /// <param name="seconds">超时秒数</param>
    public static CliStructuredError TimeoutAwaitDiagnostic(int seconds) =>
        new("TIMEOUT_AWAIT_DIAGNOSTIC",
            $"--await {seconds}s 诊断超时，进程强制退出",
            "请增加 --await 的值，或检查是否有卡死操作",
            retryable: true);

    // ── 冲突类 (CONFLICT_) ──

    /// <summary>工作目录未信任</summary>
    public static CliStructuredError ConflictWorkspaceNotTrusted(string path) =>
        new("CONFLICT_WORKSPACE_NOT_TRUSTED",
            $"工作目录未被信任: {path}",
            "请使用 --trust 参数自动信任，或在交互模式下确认信任",
            retryable: false);

    /// <summary>操作被权限拒绝</summary>
    public static CliStructuredError ConflictPermissionDenied(string operation) =>
        new("CONFLICT_PERMISSION_DENIED",
            $"操作被权限拒绝: {operation}",
            "确认需要启动新会话时，设置 JCC_ALLOW_NESTED_LAUNCH=1 后重试",
            retryable: false);

    // ── 参数类 (ARG_) ──

    /// <summary>参数解析错误</summary>
    public static CliStructuredError ArgParseError(string detail) =>
        new("ARG_PARSE_ERROR",
            detail,
            "使用 --help 查看可用选项",
            retryable: false);

    /// <summary>缺少必需参数</summary>
    public static CliStructuredError ArgMissingRequired(string paramName) =>
        new("ARG_MISSING_REQUIRED",
            $"缺少必需参数: {paramName}",
            "使用 --help 查看参数说明",
            retryable: false);

    /// <summary>未知选项 — Rust 风格报错，不静默吞掉</summary>
    public static CliStructuredError ArgUnknownOption(string option) =>
        new("ARG_UNKNOWN_OPTION",
            $"未知选项 '{option}'",
            "可用选项见 jcc --help",
            retryable: false);

    /// <summary>key=value 参数格式错误 — Rust 风格位置指示</summary>
    public static CliStructuredError ArgInvalidKeyValueFormat(string token, string detail) =>
        new("ARG_INVALID_KV_FORMAT",
            detail,
            "参数支持两种格式: key=value (如 pr_number=201) 或 JSON (如 {\"pr_number\":201})",
            retryable: false);

    /// <summary>
    /// 工具参数名不存在 — 提示里带该工具的真实参数名与相近建议，
    /// 让调用方知道正确写法，而不是换个命令瞎试。
    /// </summary>
    public static CliStructuredError ArgUnknownToolParameter(string toolName, string paramName, string availableHint) =>
        new("ARG_UNKNOWN_TOOL_PARAMETER",
            $"工具 '{toolName}' 没有参数 '{paramName}'",
            availableHint,
            retryable: false);

    /// <summary>工具缺少必填参数</summary>
    /// <param name="toolName">工具名。</param>
    /// <param name="paramNames">缺失的必填参数名（逗号分隔）。</param>
    /// <param name="hint">提示覆盖（统一入口调用基础工具时给「正确写法 + 参数详情」）；null 用默认 mcp_schema 提示。</param>
    public static CliStructuredError ArgMissingToolParameter(string toolName, string paramNames, string? hint = null) =>
        new("ARG_MISSING_TOOL_PARAMETER",
            $"工具 '{toolName}' 缺少必填参数: {paramNames}",
            hint ?? $"用 jcc mcp_schema {toolName} 查看参数表",
            retryable: false);

    // ── 工具类 (TOOL_) ──

    /// <summary>工具执行失败</summary>
    public static CliStructuredError ToolExecutionFailed(string toolName, string? detail = null) =>
        new("TOOL_EXECUTION_FAILED",
            $"工具 '{toolName}' 执行失败{(detail is not null ? $": {detail}" : "")}",
            "请检查工具参数是否正确，或在交互模式下查看详细错误",
            retryable: false);

    /// <summary>MCP 连接失败</summary>
    public static CliStructuredError ToolMcpConnectionFailed(string serverName, string? detail = null) =>
        new("TOOL_MCP_CONNECTION_FAILED",
            $"MCP 服务器 '{serverName}' 连接失败{(detail is not null ? $": {detail}" : "")}",
            "请检查 MCP 服务器配置和运行状态",
            retryable: true);
}