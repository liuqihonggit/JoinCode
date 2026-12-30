namespace JoinCode.Cli.Output;

[System.Text.Json.Serialization.JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(SdkTextBlock), "text")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(SdkThinkingBlock), "thinking")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(SdkToolUseBlock), "tool_use")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(SdkToolResultBlock), "tool_result")]
public abstract record SdkContentBlock;

public sealed record SdkTextBlock : SdkContentBlock {
    /// <summary>文本内容</summary>
    public string Text { get; init; } = string.Empty;
}

public sealed record SdkThinkingBlock : SdkContentBlock {
    /// <summary>思考内容</summary>
    public string Thinking { get; init; } = string.Empty;
}

public sealed record SdkToolUseBlock : SdkContentBlock {
    /// <summary>工具调用标识</summary>
    public string Id { get; init; } = string.Empty;
    /// <summary>工具名称</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>工具参数 JSON 对象 — 对齐基准侧 tool_use.input 为 JSON 对象而非字符串</summary>
    public System.Text.Json.JsonElement Input { get; init; }
}

public sealed record SdkToolResultBlock : SdkContentBlock {
    /// <summary>对应的 tool_use id</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_id")]
    public ToolUseId ToolUseId { get; init; } = ToolUseId.Empty;
    /// <summary>工具结果文本</summary>
    public string Content { get; init; } = string.Empty;
    /// <summary>是否为错误</summary>
    [System.Text.Json.Serialization.JsonPropertyName("is_error")]
    public bool IsError { get; init; }
}

public sealed record SdkMessageBody {
    /// <summary>消息角色</summary>
    public string Role { get; init; } = "assistant";
    /// <summary>内容块数组</summary>
    public System.Collections.Generic.List<SdkContentBlock>? Content { get; init; }
}

/// <summary>SDK 消息基类 — 统一 Uuid + SessionId 字段，子类通过 Create() 工厂方法自动填充默认值</summary>
public abstract record SdkMessageBase {
    /// <summary>消息唯一标识</summary>
    public string? Uuid { get; init; }
    /// <summary>会话标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("session_id")]
    public SessionId? SessionId { get; init; }

    /// <summary>
    /// 查询身份（ADR 0165 / TASK137）— 一条进程可承载多次查询（SDK 流式输入、bridge_serve），
    /// 消费方据此把消息归到具体查询。null = 作用域外发出（如 system/init 握手），不写字段。
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("query_id")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public QueryId? QueryId { get; init; }

    /// <summary>生成新的标准 UUID 字符串</summary>
    protected static string NewUuid() => System.Guid.NewGuid().ToString();
}

public sealed record SdkAssistantMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "assistant";
    /// <summary>消息体</summary>
    public required SdkMessageBody Message { get; init; }
    /// <summary>父工具调用标识（子代理嵌套）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("parent_tool_use_id")]
    public ToolUseId? ParentToolUseId { get; init; }
    /// <summary>错误类型（authentication_failed/billing_error/rate_limit/invalid_request/server_error/unknown/max_output_tokens）— 对齐基准侧 assistant.error 字段</summary>
    public string? Error { get; init; }
    /// <summary>创建带默认 Uuid 的实例</summary>
    public static SdkAssistantMessage Create(SdkMessageBody message, SessionId? sessionId) => new() { Message = message, Uuid = NewUuid(), SessionId = sessionId };
}

public sealed record SdkUserMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "user";
    /// <summary>消息体</summary>
    public required SdkMessageBody Message { get; init; }
    /// <summary>父工具调用标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("parent_tool_use_id")]
    public ToolUseId? ParentToolUseId { get; init; }
    /// <summary>结构化工具输出 — 对齐基准侧 tool_use_result（object 类型，C# 侧用 JsonElement 保留结构）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_result")]
    public System.Text.Json.JsonElement? ToolUseResult { get; init; }
    /// <summary>是否为合成消息 — 对齐基准侧 isSynthetic 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("isSynthetic")]
    public bool? IsSynthetic { get; init; }
    /// <summary>消息优先级（now/next/later）— 对齐基准侧 priority 字段</summary>
    public string? Priority { get; init; }
    /// <summary>ISO 时间戳 — 对齐基准侧 timestamp 字段</summary>
    public string? Timestamp { get; init; }
    /// <summary>是否为回放消息 — 对齐基准侧 isReplay 字段（replay user message 标记）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("isReplay")]
    public bool? IsReplay { get; init; }
    /// <summary>创建带默认 Uuid 的实例</summary>
    public static SdkUserMessage Create(SdkMessageBody message, SessionId? sessionId) => new() { Message = message, Uuid = NewUuid(), SessionId = sessionId };
}

public sealed record SdkMcpServer {
    /// <summary>服务器名称</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>连接状态</summary>
    public string Status { get; init; } = "connected";
}

/// <summary>插件信息 — 对齐基准侧 plugins 数组元素 {name, path, source?}</summary>
public sealed record SdkPlugin {
    /// <summary>插件名称</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>插件路径</summary>
    public string Path { get; init; } = string.Empty;
    /// <summary>插件来源（plugin/policy）</summary>
    public string? Source { get; init; }
}

public sealed record SdkSystemInitMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "init";
    /// <summary>版本号</summary>
    [System.Text.Json.Serialization.JsonPropertyName("claude_code_version")]
    public string ClaudeCodeVersion { get; init; } = string.Empty;
    /// <summary>当前工作目录</summary>
    public string Cwd { get; init; } = string.Empty;
    /// <summary>模型标识</summary>
    public string Model { get; init; } = string.Empty;
    /// <summary>可用工具列表</summary>
    public System.Collections.Generic.List<string> Tools { get; init; } = [];
    /// <summary>MCP 服务器列表</summary>
    [System.Text.Json.Serialization.JsonPropertyName("mcp_servers")]
    public System.Collections.Generic.List<SdkMcpServer> McpServers { get; init; } = [];
    /// <summary>权限模式 — 对齐基准侧 permissionMode（camelCase）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("permissionMode")]
    public string PermissionMode { get; init; } = SdkProtocolDefaults.PermissionModeDefault;
    /// <summary>技能列表</summary>
    public System.Collections.Generic.List<string> Skills { get; init; } = [];
    /// <summary>可用子代理列表 — 对齐基准侧 agents 字段</summary>
    public System.Collections.Generic.List<string> Agents { get; init; } = [];
    /// <summary>API Key 来源（user/project/org/temporary/oauth）— 对齐基准侧 apiKeySource 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("apiKeySource")]
    public string ApiKeySource { get; init; } = SdkProtocolDefaults.ApiKeySourceUser;
    /// <summary>Beta 特性列表 — 对齐基准侧 betas 字段</summary>
    public System.Collections.Generic.List<string> Betas { get; init; } = [];
    /// <summary>斜杠命令列表 — 对齐基准侧 slash_commands 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("slash_commands")]
    public System.Collections.Generic.List<string> SlashCommands { get; init; } = [];
    /// <summary>输出风格 — 对齐基准侧 output_style 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("output_style")]
    public string OutputStyle { get; init; } = SdkProtocolDefaults.OutputStyleDefault;
    /// <summary>插件列表 — 对齐基准侧 plugins 字段</summary>
    public System.Collections.Generic.List<SdkPlugin> Plugins { get; init; } = [];
    /// <summary>快速模式状态（off/cooldown/on）— 对齐基准侧 fast_mode_state 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("fast_mode_state")]
    public string? FastModeState { get; init; }
    /// <summary>创建带默认 Uuid 的实例</summary>
    public static SdkSystemInitMessage Create(SessionId? sessionId) => new() { Uuid = NewUuid(), SessionId = sessionId };
}

public sealed record SdkUsage {
    /// <summary>输入 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("input_tokens")]
    public int InputTokens { get; init; }
    /// <summary>输出 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("output_tokens")]
    public int OutputTokens { get; init; }
    /// <summary>缓存创建 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("cache_creation_input_tokens")]
    public int? CacheCreationInputTokens { get; init; }
    /// <summary>缓存读取 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("cache_read_input_tokens")]
    public int? CacheReadInputTokens { get; init; }
}

public sealed record SdkModelUsage {
    /// <summary>输入 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("inputTokens")]
    public int InputTokens { get; init; }
    /// <summary>输出 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("outputTokens")]
    public int OutputTokens { get; init; }
    /// <summary>缓存读取 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("cacheReadInputTokens")]
    public int CacheReadInputTokens { get; init; }
    /// <summary>缓存创建 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("cacheCreationInputTokens")]
    public int CacheCreationInputTokens { get; init; }
    /// <summary>网络搜索请求数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("webSearchRequests")]
    public int WebSearchRequests { get; init; }
    /// <summary>成本美元</summary>
    [System.Text.Json.Serialization.JsonPropertyName("costUSD")]
    public decimal CostUSD { get; init; }
    /// <summary>上下文窗口大小</summary>
    [System.Text.Json.Serialization.JsonPropertyName("contextWindow")]
    public int ContextWindow { get; init; }
    /// <summary>最大输出 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("maxOutputTokens")]
    public int MaxOutputTokens { get; init; }
}

public sealed record SdkPermissionDenial {
    /// <summary>被拒绝的工具名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_name")]
    public string ToolName { get; init; } = string.Empty;
    /// <summary>工具调用标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_id")]
    public ToolUseId ToolUseId { get; init; } = ToolUseId.Empty;
    /// <summary>工具输入参数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_input")]
    public System.Text.Json.JsonElement ToolInput { get; init; }
}

public sealed record SdkResultMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "result";
    /// <summary>结果子类型（success/error_during_execution 等）</summary>
    public string Subtype { get; init; } = "success";
    /// <summary>总耗时毫秒</summary>
    [System.Text.Json.Serialization.JsonPropertyName("duration_ms")]
    public long DurationMs { get; init; }
    /// <summary>API 耗时毫秒</summary>
    [System.Text.Json.Serialization.JsonPropertyName("duration_api_ms")]
    public long DurationApiMs { get; init; }
    /// <summary>是否错误</summary>
    [System.Text.Json.Serialization.JsonPropertyName("is_error")]
    public bool IsError { get; init; }
    /// <summary>对话轮次</summary>
    [System.Text.Json.Serialization.JsonPropertyName("num_turns")]
    public int NumTurns { get; init; }
    /// <summary>最终结果文本 — error result 时为 null（序列化跳过），对齐基准侧 error result 无 result 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("result")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Result { get; init; }
    /// <summary>停止原因</summary>
    [System.Text.Json.Serialization.JsonPropertyName("stop_reason")]
    public string? StopReason { get; init; }
    /// <summary>总成本美元</summary>
    [System.Text.Json.Serialization.JsonPropertyName("total_cost_usd")]
    public decimal TotalCostUsd { get; init; }
    /// <summary>token 用量</summary>
    public SdkUsage? Usage { get; init; }
    /// <summary>按模型统计的用量 — 对齐基准侧 modelUsage 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("modelUsage")]
    public System.Collections.Generic.Dictionary<string, SdkModelUsage>? ModelUsage { get; init; }
    /// <summary>权限拒绝列表 — 对齐基准侧 permission_denials 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("permission_denials")]
    public System.Collections.Generic.List<SdkPermissionDenial> PermissionDenials { get; init; } = [];
    /// <summary>错误消息列表 — error result 时填充</summary>
    public System.Collections.Generic.List<string> Errors { get; init; } = [];
    /// <summary>结构化输出 — 对齐基准侧 structured_output 字段（仅 success result）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("structured_output")]
    public System.Text.Json.JsonElement? StructuredOutput { get; init; }
    /// <summary>快速模式状态（off/cooldown/on）— 对齐基准侧 fast_mode_state 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("fast_mode_state")]
    public string? FastModeState { get; init; }
    /// <summary>创建带默认 Uuid 的实例</summary>
    public static SdkResultMessage Create(SessionId? sessionId) => new() { Uuid = NewUuid(), SessionId = sessionId };
}

public sealed record SdkToolProgressMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "tool_progress";
    /// <summary>工具调用标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_id")]
    public ToolUseId ToolUseId { get; init; } = ToolUseId.Empty;
    /// <summary>工具名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_name")]
    public string ToolName { get; init; } = string.Empty;
    /// <summary>父工具调用标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("parent_tool_use_id")]
    public ToolUseId? ParentToolUseId { get; init; }
    /// <summary>已用秒数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("elapsed_time_seconds")]
    public double ElapsedTimeSeconds { get; init; }
    /// <summary>任务标识 — 对齐基准侧 task_id 字段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("task_id")]
    public TaskId? TaskId { get; init; }
    /// <summary>创建带默认 Uuid 的实例</summary>
    public static SdkToolProgressMessage Create(SessionId? sessionId) => new() { Uuid = NewUuid(), SessionId = sessionId };
}

/// <summary>会话状态变更消息 — 对齐基准侧 system/session_state_changed 事件，state: idle|running|requires_action</summary>
public sealed record SdkSessionStateChangedMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "session_state_changed";
    /// <summary>会话状态（idle/running/requires_action）— 对齐基准侧 state 字段</summary>
    public string State { get; init; } = "idle";
    /// <summary>创建带默认 Uuid 的实例</summary>
    public static SdkSessionStateChangedMessage Create(SessionId? sessionId, string state) => new() { Uuid = NewUuid(), SessionId = sessionId, State = state };
}

/// <summary>API 重试消息 — 对齐基准侧 system/api_retry 事件</summary>
public sealed record SdkApiRetryMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "api_retry";
    /// <summary>重试次数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("attempt")]
    public int Attempt { get; init; }
    /// <summary>最大重试次数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("max_retries")]
    public int MaxRetries { get; init; }
    /// <summary>重试延迟毫秒数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("retry_delay_ms")]
    public int RetryDelayMs { get; init; }
    /// <summary>错误状态码</summary>
    [System.Text.Json.Serialization.JsonPropertyName("error_status")]
    public int? ErrorStatus { get; init; }
    /// <summary>错误原因</summary>
    public string? Error { get; init; }
    /// <summary>创建带默认 Uuid 的 API 重试消息实例</summary>
    public static SdkApiRetryMessage Create(SessionId? sessionId, int attempt, int maxRetries, int delayMs, string reason) => new() { Uuid = NewUuid(), SessionId = sessionId, Attempt = attempt, MaxRetries = maxRetries, RetryDelayMs = delayMs, Error = reason };
}

/// <summary>压缩边界消息 — 对齐基准侧 system/compact_boundary 事件</summary>
public sealed record SdkCompactBoundaryMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "compact_boundary";
    /// <summary>压缩元数据</summary>
    [System.Text.Json.Serialization.JsonPropertyName("compact_metadata")]
    public SdkCompactMetadata? CompactMetadata { get; init; }
    /// <summary>创建带默认 Uuid 的压缩边界消息实例</summary>
    public static SdkCompactBoundaryMessage Create(SessionId? sessionId, SdkCompactMetadata? metadata) => new() { Uuid = NewUuid(), SessionId = sessionId, CompactMetadata = metadata };
}

public sealed record SdkCompactMetadata {
    /// <summary>压缩触发原因</summary>
    public string? Trigger { get; init; }
    /// <summary>压缩前 token 数</summary>
    [System.Text.Json.Serialization.JsonPropertyName("pre_tokens")]
    public long PreTokens { get; init; }
    /// <summary>保留的对话片段</summary>
    [System.Text.Json.Serialization.JsonPropertyName("preserved_segment")]
    public string? PreservedSegment { get; init; }
}

/// <summary>状态消息 — 对齐基准侧 system/status 事件</summary>
public sealed record SdkStatusMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "status";
    /// <summary>状态描述</summary>
    public string? Status { get; init; }
    /// <summary>权限模式</summary>
    [System.Text.Json.Serialization.JsonPropertyName("permissionMode")]
    public string? PermissionMode { get; init; }
    /// <summary>创建带默认 Uuid 的状态消息实例</summary>
    public static SdkStatusMessage Create(SessionId? sessionId, string? status) => new() { Uuid = NewUuid(), SessionId = sessionId, Status = status };
}

/// <summary>认证状态消息 — 对齐基准侧 auth_status 事件</summary>
public sealed record SdkAuthStatusMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "auth_status";
    /// <summary>是否正在认证</summary>
    [System.Text.Json.Serialization.JsonPropertyName("isAuthenticating")]
    public bool IsAuthenticating { get; init; }
    /// <summary>认证输出信息列表</summary>
    public System.Collections.Generic.List<string> Output { get; init; } = [];
    /// <summary>认证错误信息</summary>
    public string? Error { get; init; }
    /// <summary>创建带默认 Uuid 的认证状态消息实例</summary>
    public static SdkAuthStatusMessage Create(SessionId? sessionId, bool isAuthenticating) => new() { Uuid = NewUuid(), SessionId = sessionId, IsAuthenticating = isAuthenticating };
}

/// <summary>Hook 开始消息 — 对齐基准侧 system/hook_started 事件</summary>
public sealed record SdkHookStartedMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "hook_started";
    /// <summary>Hook 标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_id")]
    public HookId HookId { get; init; } = HookId.Empty;
    /// <summary>Hook 名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_name")]
    public string HookName { get; init; } = string.Empty;
    /// <summary>Hook 事件类型</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_event")]
    public string HookEvent { get; init; } = string.Empty;
    /// <summary>创建带默认 Uuid 的 Hook 开始消息实例</summary>
    public static SdkHookStartedMessage Create(SessionId? sessionId, HookId hookId, string hookName, string hookEvent) => new() { Uuid = NewUuid(), SessionId = sessionId, HookId = hookId, HookName = hookName, HookEvent = hookEvent };
}

/// <summary>Hook 进度消息 — 对齐基准侧 system/hook_progress 事件</summary>
public sealed record SdkHookProgressMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "hook_progress";
    /// <summary>Hook 标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_id")]
    public HookId HookId { get; init; } = HookId.Empty;
    /// <summary>Hook 名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_name")]
    public string HookName { get; init; } = string.Empty;
    /// <summary>Hook 事件类型</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_event")]
    public string HookEvent { get; init; } = string.Empty;
    /// <summary>标准输出</summary>
    public string? Stdout { get; init; }
    /// <summary>标准错误输出</summary>
    public string? Stderr { get; init; }
    /// <summary>输出内容</summary>
    public string? Output { get; init; }
    /// <summary>创建带默认 Uuid 的 Hook 进度消息实例</summary>
    public static SdkHookProgressMessage Create(SessionId? sessionId, HookId hookId, string hookName, string hookEvent) => new() { Uuid = NewUuid(), SessionId = sessionId, HookId = hookId, HookName = hookName, HookEvent = hookEvent };
}

/// <summary>Hook 响应消息 — 对齐基准侧 system/hook_response 事件</summary>
public sealed record SdkHookResponseMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "hook_response";
    /// <summary>Hook 标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_id")]
    public HookId HookId { get; init; } = HookId.Empty;
    /// <summary>Hook 名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_name")]
    public string HookName { get; init; } = string.Empty;
    /// <summary>Hook 事件类型</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_event")]
    public string HookEvent { get; init; } = string.Empty;
    /// <summary>输出内容</summary>
    public string? Output { get; init; }
    /// <summary>标准输出</summary>
    public string? Stdout { get; init; }
    /// <summary>标准错误输出</summary>
    public string? Stderr { get; init; }
    /// <summary>退出码</summary>
    [System.Text.Json.Serialization.JsonPropertyName("exit_code")]
    public int? ExitCode { get; init; }
    /// <summary>执行结果（success/error/aborted）</summary>
    public string? Outcome { get; init; }
    /// <summary>创建带默认 Uuid 的 Hook 响应消息实例</summary>
    public static SdkHookResponseMessage Create(SessionId? sessionId, HookId hookId, string hookName, string hookEvent) => new() { Uuid = NewUuid(), SessionId = sessionId, HookId = hookId, HookName = hookName, HookEvent = hookEvent };
}

/// <summary>任务开始消息 — 对齐基准侧 system/task_started 事件</summary>
public sealed record SdkTaskStartedMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "task_started";
    /// <summary>任务标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("task_id")]
    public TaskId TaskId { get; init; } = TaskId.Empty;
    /// <summary>关联的工具调用标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_id")]
    public ToolUseId? ToolUseId { get; init; }
    /// <summary>任务描述</summary>
    public string Description { get; init; } = string.Empty;
    /// <summary>任务类型</summary>
    [System.Text.Json.Serialization.JsonPropertyName("task_type")]
    public string? TaskType { get; init; }
    /// <summary>工作流名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("workflow_name")]
    public string? WorkflowName { get; init; }
    /// <summary>任务提示词</summary>
    public string? Prompt { get; init; }
    /// <summary>创建带默认 Uuid 的任务开始消息实例</summary>
    public static SdkTaskStartedMessage Create(SessionId? sessionId, TaskId taskId, string description) => new() { Uuid = NewUuid(), SessionId = sessionId, TaskId = taskId, Description = description };
}

/// <summary>任务进度消息 — 对齐基准侧 system/task_progress 事件</summary>
public sealed record SdkTaskProgressMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "task_progress";
    /// <summary>任务标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("task_id")]
    public TaskId TaskId { get; init; } = TaskId.Empty;
    /// <summary>关联的工具调用标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_id")]
    public ToolUseId? ToolUseId { get; init; }
    /// <summary>任务描述</summary>
    public string Description { get; init; } = string.Empty;
    /// <summary>token 用量</summary>
    public SdkUsage? Usage { get; init; }
    /// <summary>最后使用的工具名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("last_tool_name")]
    public string? LastToolName { get; init; }
    /// <summary>任务摘要</summary>
    public string? Summary { get; init; }
    /// <summary>创建带默认 Uuid 的任务进度消息实例</summary>
    public static SdkTaskProgressMessage Create(SessionId? sessionId, TaskId taskId, string description) => new() { Uuid = NewUuid(), SessionId = sessionId, TaskId = taskId, Description = description };
}

/// <summary>任务通知消息 — 对齐基准侧 system/task_notification 事件</summary>
public sealed record SdkTaskNotificationMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "task_notification";
    /// <summary>任务标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("task_id")]
    public TaskId TaskId { get; init; } = TaskId.Empty;
    /// <summary>关联的工具调用标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_id")]
    public ToolUseId? ToolUseId { get; init; }
    /// <summary>任务状态</summary>
    public string Status { get; init; } = string.Empty;
    /// <summary>输出文件路径</summary>
    [System.Text.Json.Serialization.JsonPropertyName("output_file")]
    public string OutputFile { get; init; } = string.Empty;
    /// <summary>任务摘要</summary>
    public string Summary { get; init; } = string.Empty;
    /// <summary>token 用量</summary>
    public SdkUsage? Usage { get; init; }
    /// <summary>创建带默认 Uuid 的任务通知消息实例</summary>
    public static SdkTaskNotificationMessage Create(SessionId? sessionId, TaskId taskId, string status, string summary) => new() { Uuid = NewUuid(), SessionId = sessionId, TaskId = taskId, Status = status, Summary = summary };
}

/// <summary>工具使用摘要消息 — 对齐基准侧 tool_use_summary 事件</summary>
public sealed record SdkToolUseSummaryMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "tool_use_summary";
    /// <summary>任务摘要</summary>
    public string Summary { get; init; } = string.Empty;
    /// <summary>前置工具调用标识列表</summary>
    [System.Text.Json.Serialization.JsonPropertyName("preceding_tool_use_ids")]
    public System.Collections.Generic.List<string> PrecedingToolUseIds { get; init; } = [];
    /// <summary>创建带默认 Uuid 的工具使用摘要消息实例</summary>
    public static SdkToolUseSummaryMessage Create(SessionId? sessionId, string summary) => new() { Uuid = NewUuid(), SessionId = sessionId, Summary = summary };
}

/// <summary>速率限制事件消息 — 对齐基准侧 rate_limit_event 事件</summary>
public sealed record SdkRateLimitEventMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "rate_limit_event";
    /// <summary>速率限制信息</summary>
    [System.Text.Json.Serialization.JsonPropertyName("rate_limit_info")]
    public SdkRateLimitInfo? RateLimitInfo { get; init; }
    /// <summary>创建带默认 Uuid 的速率限制事件消息实例</summary>
    public static SdkRateLimitEventMessage Create(SessionId? sessionId, SdkRateLimitInfo? info) => new() { Uuid = NewUuid(), SessionId = sessionId, RateLimitInfo = info };
}

public sealed record SdkRateLimitInfo {
    /// <summary>状态描述</summary>
    public string? Status { get; init; }
    /// <summary>限制重置时间</summary>
    [System.Text.Json.Serialization.JsonPropertyName("resetsAt")]
    public string? ResetsAt { get; init; }
    /// <summary>速率限制类型</summary>
    [System.Text.Json.Serialization.JsonPropertyName("rateLimitType")]
    public string? RateLimitType { get; init; }
}

/// <summary>
/// Hook 系统旁白消息 — 语义对齐基准侧 attachment <c>hook_system_message</c>。
/// <para>SDK 协议没有 attachment 通道，但 NDJSON 消费方仍需要一个可辨识的 <c>system</c> 子类型；
/// 这里用 <c>system/hook_system_message</c> 承载 <c>content</c>，字段名与基准 attachment 一致。</para>
/// </summary>
public sealed record SdkHookSystemMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型 — 对齐基准 attachment 类型 <c>hook_system_message</c></summary>
    public string Subtype => "hook_system_message";
    /// <summary>旁白文本 — 对齐基准 attachment 的 content</summary>
    public string Content { get; init; } = string.Empty;
    /// <summary>Hook 名称 — 本仓 <c>IEventConsumer.OnSystemNotice</c> 当前不携带，保留 null 不写</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_name")]
    public string? HookName { get; init; }
    /// <summary>Hook 事件 — 同上，保留 null 不写</summary>
    [System.Text.Json.Serialization.JsonPropertyName("hook_event")]
    public string? HookEvent { get; init; }
    /// <summary>关联工具调用标识 — 同上，保留 null 不写</summary>
    [System.Text.Json.Serialization.JsonPropertyName("tool_use_id")]
    public ToolUseId? ToolUseId { get; init; }
    /// <summary>创建带默认 Uuid 的 Hook 系统旁白消息实例</summary>
    public static SdkHookSystemMessage Create(SessionId? sessionId, string content) => new() { Uuid = NewUuid(), SessionId = sessionId, Content = content };
}

/// <summary>本地命令输出消息 — 对齐基准侧 system/local_command_output 事件</summary>
public sealed record SdkLocalCommandOutputMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "local_command_output";
    /// <summary>命令输出内容</summary>
    public string Content { get; init; } = string.Empty;
    /// <summary>创建带默认 Uuid 的本地命令输出消息实例</summary>
    public static SdkLocalCommandOutputMessage Create(SessionId? sessionId, string content) => new() { Uuid = NewUuid(), SessionId = sessionId, Content = content };
}

/// <summary>持久化文件信息 — 对齐基准侧 files_persisted.files 数组元素</summary>
public sealed record SdkPersistedFile {
    /// <summary>文件名</summary>
    public string Filename { get; init; } = string.Empty;
    /// <summary>文件标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("file_id")]
    public string FileId { get; init; } = string.Empty;
}

/// <summary>持久化失败文件信息 — 对齐基准侧 files_persisted.failed 数组元素</summary>
public sealed record SdkFailedFile {
    /// <summary>文件名</summary>
    public string Filename { get; init; } = string.Empty;
    /// <summary>失败原因</summary>
    public string Error { get; init; } = string.Empty;
}

/// <summary>文件持久化事件消息 — 对齐基准侧 system/files_persisted 事件</summary>
public sealed record SdkFilesPersistedMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "files_persisted";
    /// <summary>成功持久化的文件列表</summary>
    public System.Collections.Generic.List<SdkPersistedFile> Files { get; init; } = [];
    /// <summary>持久化失败的文件列表</summary>
    public System.Collections.Generic.List<SdkFailedFile> Failed { get; init; } = [];
    /// <summary>处理时间戳</summary>
    [System.Text.Json.Serialization.JsonPropertyName("processed_at")]
    public string ProcessedAt { get; init; } = string.Empty;
    /// <summary>创建带默认 Uuid 的文件持久化事件消息实例</summary>
    public static SdkFilesPersistedMessage Create(SessionId? sessionId) => new() { Uuid = NewUuid(), SessionId = sessionId };
}

/// <summary>引导完成消息 — 对齐基准侧 system/elicitation_complete 事件</summary>
public sealed record SdkElicitationCompleteMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "system";
    /// <summary>消息子类型</summary>
    public string Subtype => "elicitation_complete";
    /// <summary>MCP 服务器名称</summary>
    [System.Text.Json.Serialization.JsonPropertyName("mcp_server_name")]
    public string McpServerName { get; init; } = string.Empty;
    /// <summary>引导标识</summary>
    [System.Text.Json.Serialization.JsonPropertyName("elicitation_id")]
    public ElicitationId ElicitationId { get; init; } = ElicitationId.Empty;
    /// <summary>创建带默认 Uuid 的引导完成消息实例</summary>
    public static SdkElicitationCompleteMessage Create(SessionId? sessionId, string mcpServerName, ElicitationId elicitationId) => new() { Uuid = NewUuid(), SessionId = sessionId, McpServerName = mcpServerName, ElicitationId = elicitationId };
}

/// <summary>提示建议消息 — 对齐基准侧 prompt_suggestion 事件</summary>
public sealed record SdkPromptSuggestionMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "prompt_suggestion";
    /// <summary>建议内容</summary>
    public string Suggestion { get; init; } = string.Empty;
    /// <summary>创建带默认 Uuid 的提示建议消息实例</summary>
    public static SdkPromptSuggestionMessage Create(SessionId? sessionId, string suggestion) => new() { Uuid = NewUuid(), SessionId = sessionId, Suggestion = suggestion };
}

/// <summary>流式事件消息 — 对齐基准侧 stream_event 事件（--include-partial-messages 启用时输出）</summary>
public sealed record SdkStreamEventMessage : SdkMessageBase {
    /// <summary>消息类型</summary>
    public string Type => "stream_event";
    /// <summary>原始 LLM 流式事件 JSON（Anthropic API 原始事件透传）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("event")]
    public System.Text.Json.JsonElement Event { get; init; }
    /// <summary>父工具调用 ID（子代理场景下设置，主对话为 null）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("parent_tool_use_id")]
    public ToolUseId? ParentToolUseId { get; init; }
    /// <summary>创建带默认 Uuid 的流式事件消息实例</summary>
    public static SdkStreamEventMessage Create(SessionId? sessionId, System.Text.Json.JsonElement eventJson, ToolUseId? parentToolUseId = null) => new() { Uuid = NewUuid(), SessionId = sessionId, Event = eventJson, ParentToolUseId = parentToolUseId };
}
