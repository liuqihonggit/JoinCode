namespace JoinCode.Entry;

/// <summary>
/// 启动上下文 — 跨中间件共享数据
/// </summary>
public sealed class StartupContext {
    /// <summary>
    /// 工作流配置 — 启动各步骤共享的配置根，运行时可替换引用
    /// </summary>
    public required WorkflowConfig Config { get; set; }

    /// <summary>
    /// 命令行解析选项 — 启动各步骤读取的 CLI 参数
    /// </summary>
    public required CommandLineOptions Options { get; init; }

    /// <summary>
    /// 是否非交互（<c>-p</c> / SDK / JSON 等一次性执行）— 由 NonInteractiveModeRunner 置位。
    /// <para>
    /// 用于跳过只对交互会话有意义的预热（如 CodeIndex 后台加载），避免为一次问答付 3s 启动成本。
    /// </para>
    /// </summary>
    public bool IsNonInteractive { get; init; }

    /// <summary>
    /// 主机实例 — 提供 DI 容器与服务解析
    /// </summary>
    public required IHost Host { get; init; }

    /// <summary>
    /// 文件系统抽象 — 启动各步骤用于读写文件
    /// </summary>
    public required IFileSystem FileSystem { get; init; }

    /// <summary>
    /// 获取或设置是否已具备 API Key
    /// </summary>
    public bool HasApiKey { get; set; }

    /// <summary>
    /// 获取或设置 CLI 会话实例；未初始化时为 null
    /// </summary>
    public CliSession? Session { get; set; }

    /// <summary>
    /// 引擎会话 ID — 由 SessionInitStep 从 IChatContextManager 读取并回填，
    /// 后续步骤（SessionResumeStep 等）复用；null 表示尚未初始化
    /// </summary>
    public SessionId? SessionId { get; set; }

    /// <summary>最近一回合的查询身份（TASK137）— 由执行步骤从会话读取，结果消息按它归因</summary>
    public QueryId? QueryId { get; set; }

    /// <summary>
    /// 非交互模式的提示词 — 由 PromptStep 设置，由 ExecuteStep 消费
    /// </summary>
    public string? NonInteractivePrompt { get; set; }

    /// <summary>
    /// 退出码 — 非交互模式由中间件设置，0 表示成功
    /// </summary>
    public int ExitCode { get; set; }

    /// <summary>
    /// CLI 输出契约 — JSON 模式下由 NonInteractiveModeRunner 创建，中间件可用来写结构化输出
    /// </summary>
    public Cli.Output.CliOutputContract? OutputContract { get; set; }

    /// <summary>
    /// 非交互模式的完整响应文本 — 由 ExecuteStep 设置
    /// </summary>
    public string? FullResponse { get; set; }

    /// <summary>
    /// 执行耗时（毫秒）— 由 ExecuteStep 设置
    /// </summary>
    public long? ElapsedMs { get; set; }

    /// <summary>
    /// LLM 调用轮次数 — 由 ExecuteStep 设置，对齐 ClaudeCode SDK num_turns 语义
    /// </summary>
    public int NumTurns { get; set; }

    /// <summary>
    /// token 用量 — 由 ExecuteStep 设置，对齐 ClaudeCode SDK usage 语义
    /// </summary>
    public Cli.Output.SdkUsage? Usage { get; set; }

    /// <summary>
    /// 总成本美元 — 由 ExecuteStep 设置，对齐 ClaudeCode SDK total_cost_usd 语义
    /// </summary>
    public decimal TotalCostUsd { get; set; }

    /// <summary>
    /// API 耗时毫秒 — 由 ExecuteStep 设置，对齐 ClaudeCode SDK duration_api_ms 语义
    /// </summary>
    public long ApiDurationMs { get; set; }

    /// <summary>
    /// 停止原因 — 由 ExecuteStep 设置，对齐 ClaudeCode SDK stop_reason 语义
    /// </summary>
    public string? StopReason { get; set; }

    /// <summary>
    /// 结构化输出 — 由 ExecuteStep 设置，对齐 ClaudeCode SDK structured_output 语义
    /// 当 --json-schema 参数提供且合成工具验证通过时，填充验证数据到 result 消息
    /// </summary>
    public System.Text.Json.JsonElement? StructuredOutput { get; set; }

    /// <summary>
    /// 权限拒绝列表 — 由 ExecuteStep 从 CliEventConsumer 收集，对齐 ClaudeCode SDK permission_denials 语义
    /// </summary>
    public System.Collections.Generic.List<Cli.Output.SdkPermissionDenial> PermissionDenials { get; set; } = [];

    /// <summary>
    /// 结构化错误 — 由中间件（ExecuteStep/SessionResumeStep 等）在捕获异常或管道内错误时设置，
    /// NonInteractiveModeRunner 最终输出统一 JSON 信封时读取，同时包含 data 和 error 字段（Bug 16 统一格式）
    /// </summary>
    public Cli.Output.CliStructuredError? StructuredError { get; set; }

    /// <summary>
    /// 用户在启动时选择要 dump 的调试信息类别 — 由 DebugDumpPromptStep 设置，由 InitDebugDumpStep 消费
    /// 决策: 位标志枚举而非 bool，支持用户选择组合（如 Init+Prompt）
    /// 决策: 询问放在 WorkspaceTrustStep 之后（用户要求），dump 放在 SystemPromptApplyStep 之后（确保 system prompt 已应用）
    /// </summary>
    public DebugDumpSection DebugDumpChoice { get; set; } = DebugDumpSection.None;
}