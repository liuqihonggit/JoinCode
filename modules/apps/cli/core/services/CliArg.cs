namespace JoinCode;

/// <summary>
/// 命令行参数枚举 — [CliOption] 由 CliOptionGenerator 自动生成 CliArgParser + CliArgParseResult
/// 参数名引用 JccCliArgEnumConstants（由 JccCliArg 枚举 + [EnumValue] 生成），确保参数名单一数据源
/// </summary>
public enum CliArg {
    /// <summary>显示帮助信息</summary>
    [CliOption(JccCliArgEnumConstants.Help, "-h", "显示帮助信息", Category = "基础")]
    Help,

    /// <summary>显示版本信息</summary>
    [CliOption(JccCliArgEnumConstants.Version, "-v", "显示版本信息", Category = "基础")]
    Version,

    /// <summary>命名管道通信</summary>
    [CliOption(JccCliArgEnumConstants.Pipe, "", "命名管道通信", AcceptsValue = true, Category = "基础")]
    Pipe,

    /// <summary>非交互模式提示词</summary>
    [CliOption(JccCliArgEnumConstants.Prompt, "-p", "非交互模式提示词", AcceptsValue = true, Category = "基础", Example = "jcc -p \"解释这段代码\"")]
    Prompt,

    /// <summary>从 UTF-8 文本文件读取非交互提示词（--file &lt;路径&gt;）</summary>
    [CliOption(JccCliArgEnumConstants.PromptFile, "", "从 UTF-8 文本文件读取提示词（多行/含中文，自动去除 BOM）", AcceptsValue = true, Category = "基础", Example = "jcc --file prompt.txt")]
    PromptFile,

    /// <summary>指定模型</summary>
    [CliOption(JccCliArgEnumConstants.Model, "-m", "指定模型", AcceptsValue = true, Category = "基础", Example = "jcc -m <model-id> -p \"hello\"", EnvVar = "JCC_MODEL_ID")]
    Model,

    /// <summary>切换供应商（自动匹配 settings.json vendor 预设中的同名配置）</summary>
    [CliOption(JccCliArgEnumConstants.Vendor, "", "切换供应商（自动匹配 settings.json vendor 预设中的同名配置）", AcceptsValue = true, Category = "基础", Example = "jcc --vendor test-provider -p \"hello\"", EnvVar = "JCC_VENDOR")]
    Vendor,

    /// <summary>设置推理力度（会话初始值，等价 /effort；受 CliTuningParams 开关门控）</summary>
    [CliOption(JccCliArgEnumConstants.Effort, "", "设置推理力度 (low/medium/high/max/xhigh/auto/unset)", AcceptsValue = true, Category = "基础", Example = "jcc --effort high -p \"hello\"", EnvVar = "JCC_EFFORT_LEVEL")]
    Effort,

    /// <summary>设置回复详略程度（受 CliTuningParams 开关门控）</summary>
    [CliOption(JccCliArgEnumConstants.Verbosity, "", "设置回复详略程度 (low/medium/high)", AcceptsValue = true, Category = "基础", Example = "jcc --verbosity low -p \"hello\"", EnvVar = "JCC_VERBOSITY")]
    Verbosity,

    /// <summary>设置推理摘要详略（受 CliTuningParams / CliTuningSummary 开关门控）</summary>
    [CliOption(JccCliArgEnumConstants.ReasoningSummary, "", "设置推理摘要详略 (auto/concise/detailed/none)", AcceptsValue = true, Category = "基础", Example = "jcc --reasoning-summary auto -p \"hello\"", EnvVar = "JCC_REASONING_SUMMARY")]
    ReasoningSummary,

    /// <summary>强制非交互模式</summary>
    [CliOption(JccCliArgEnumConstants.NonInteractive, "", "强制非交互模式", Category = "输出")]
    NonInteractive,

    /// <summary>跳过所有确认提示（AI 驱动用，走交互模式但不弹确认框）</summary>
    [CliOption(JccCliArgEnumConstants.NoConfirm, "", "跳过所有确认提示（AI 驱动用，走交互模式但不弹确认框）", Category = "权限")]
    NoConfirm,

    /// <summary>自动信任工作目录</summary>
    [CliOption(JccCliArgEnumConstants.Trust, "", "自动信任工作目录", Category = "权限", Example = "jcc --trust -p \"hello\"")]
    Trust,

    /// <summary>强制交互模式（即使stdin重定向也启用REPL，用于E2E测试）</summary>
    [CliOption(JccCliArgEnumConstants.ForceInteractive, "", "强制交互模式（即使stdin重定向也启用REPL，用于E2E测试）", Category = "诊断")]
    ForceInteractive,

    /// <summary>超时自动关闭秒数（超时返回 AwaitTimeout=1234，用于测试诊断卡死）</summary>
    [CliOption(JccCliArgEnumConstants.Await, "", "超时自动关闭秒数（超时返回 AwaitTimeout=1234，用于测试诊断卡死）", AcceptsValue = true, Category = "诊断", Example = "jcc --await 20 -p \"hello\"")]
    Await,

    /// <summary>启用调试日志输出（[WIRE] [STEP] [READY] 等，等效于 JCC_DEBUGLOG=1）</summary>
    [CliOption(JccCliArgEnumConstants.DebugLog, "-d", "启用调试日志输出（[WIRE] [STEP] [READY] 等，等效于 JCC_DEBUGLOG=1）", Category = "诊断", EnvVar = "JCC_DEBUGLOG")]
    DebugLog,

    /// <summary>继续最近的会话（自动选择上次会话）</summary>
    [CliOption(JccCliArgEnumConstants.Continue, "-c", "继续最近的会话（自动选择上次会话）", Category = "会话", Example = "jcc -c")]
    Continue,

    /// <summary>恢复指定会话（按 session-id 或标题关键字）</summary>
    [CliOption(JccCliArgEnumConstants.Resume, "-r", "恢复指定会话（按 session-id 或标题关键字）", AcceptsValue = true, Category = "会话", Example = "jcc -r abc123")]
    Resume,

    /// <summary>设置权限模式 (plan/auto/ask/bypass)</summary>
    [CliOption(JccCliArgEnumConstants.PermissionMode, "", "设置权限模式 (plan/auto/ask/bypass)", AcceptsValue = true, Category = "权限", RiskLevel = "write", EnvVar = "JCC_PERMISSION_MODE")]
    PermissionMode,

    /// <summary>跳过所有权限检查（等价于 --permission-mode bypass，仅在受信任环境使用）</summary>
    [CliOption(JccCliArgEnumConstants.DangerouslySkipPermissions, "", "跳过所有权限检查（等价于 --permission-mode bypass，仅在受信任环境使用）", Category = "权限", RiskLevel = "dangerous", AliasOf = JccCliArgEnumConstants.PermissionMode, AliasValue = "bypass")]
    DangerouslySkipPermissions,

    /// <summary>工具白名单（逗号分隔，如 'Read,Edit,Bash(git:*)'），仅这些工具可用</summary>
    [CliOption(JccCliArgEnumConstants.AllowedTools, "", "工具白名单（逗号分隔，如 'Read,Edit,Bash(git:*)'），仅这些工具可用", AcceptsValue = true, Category = "权限")]
    AllowedTools,

    /// <summary>工具黑名单（逗号分隔），这些工具被禁用</summary>
    [CliOption(JccCliArgEnumConstants.DisallowedTools, "", "工具黑名单（逗号分隔），这些工具被禁用", AcceptsValue = true, Category = "权限")]
    DisallowedTools,

    /// <summary>替换系统提示词（完全覆盖默认系统提示词）</summary>
    [CliOption(JccCliArgEnumConstants.SystemPrompt, "", "替换系统提示词（完全覆盖默认系统提示词）", AcceptsValue = true, Category = "提示词")]
    SystemPrompt,

    /// <summary>追加系统提示词（在默认/已加载系统提示词后附加，不覆盖）</summary>
    [CliOption(JccCliArgEnumConstants.AppendSystemPrompt, "", "追加系统提示词（在默认/已加载系统提示词后附加，不覆盖）", AcceptsValue = true, Category = "提示词")]
    AppendSystemPrompt,

    /// <summary>结构化 JSON 输出模式（子命令和非交互模式生效，交互模式保持彩色输出）</summary>
    [CliOption(JccCliArgEnumConstants.Json, "", "结构化 JSON 输出模式（子命令和非交互模式生效，交互模式保持彩色输出）", Category = "输出", Example = "jcc mcp_list --json", AliasOf = JccCliArgEnumConstants.Format, AliasValue = "json")]
    Json,

    /// <summary>输出格式 (text/json/ndjson)；默认由各命令决定（对话 text，mcp_*/slash_* 子命令 json）</summary>
    [CliOption(JccCliArgEnumConstants.Format, "", "输出格式 (text/json/ndjson)；默认由各命令决定", AcceptsValue = true, Category = "输出", Example = "jcc mcp_list --format text")]
    Format,

    /// <summary>输出格式（SDK 方言别名，等价 --format；stream-json 归一为 ndjson）</summary>
    [CliOption(JccCliArgEnumConstants.OutputFormat, "", "输出格式（SDK 方言别名，等价 --format；stream-json = ndjson）", AcceptsValue = true, Category = "输出")]
    OutputFormat,

    /// <summary>输入格式 — stream-json 表示从 stdin 逐行读 NDJSON 用户消息（一条进程多次查询）</summary>
    [CliOption(JccCliArgEnumConstants.InputFormat, "", "输入格式（stream-json = stdin 逐行读 NDJSON 用户消息）", AcceptsValue = true, Category = "输出")]
    InputFormat,

    /// <summary>回显用户消息到 stdout — bridge 父进程据此派生会话标题（对齐基准 --replay-user-messages）</summary>
    [CliOption(JccCliArgEnumConstants.ReplayUserMessages, "", "回显用户消息到 stdout（bridge 会话标题派生用）", Category = "输出")]
    ReplayUserMessages,

    /// <summary>试跑模式：只显示将要执行的操作，不实际执行</summary>
    [CliOption(JccCliArgEnumConstants.DryRun, "", "试跑模式：只显示将要执行的操作，不实际执行", Category = "权限", RiskLevel = "read", Example = "jcc --dry-run -p \"删除文件\"")]
    DryRun,

    /// <summary>跳过所有确认提示（等价于 --no-confirm，对齐架构指南 AX 模式）</summary>
    [CliOption(JccCliArgEnumConstants.Yes, "-y", "跳过所有确认提示（等价于 --no-confirm，对齐架构指南 AX 模式）", Category = "权限", Example = "jcc -y -p \"hello\"", AliasOf = JccCliArgEnumConstants.NoConfirm)]
    Yes,

    /// <summary>强制执行：跳过权限检查和确认（等价于 --permission-mode bypass）</summary>
    [CliOption(JccCliArgEnumConstants.Force, "", "强制执行：跳过权限检查和确认（等价于 --permission-mode bypass）", Category = "权限", RiskLevel = "dangerous", AliasOf = JccCliArgEnumConstants.PermissionMode, AliasValue = "bypass")]
    Force,

    /// <summary>静默模式：只输出错误信息，抑制正常输出</summary>
    [CliOption(JccCliArgEnumConstants.Quiet, "-q", "静默模式：只输出错误信息，抑制正常输出", Category = "输出")]
    Quiet,

    /// <summary>启用部分消息流式输出（仅在 --format ndjson 模式下生效，将 LLM API 原始流式事件作为 stream_event 透传）</summary>
    [CliOption(JccCliArgEnumConstants.IncludePartialMessages, "", "启用部分消息流式输出（仅在 --format ndjson 模式下生效）", Category = "输出")]
    IncludePartialMessages,

    /// <summary>JSON Schema for structured output — 动态创建 StructuredOutput 合成工具</summary>
    [CliOption(JccCliArgEnumConstants.JsonSchema, "", "结构化输出的 JSON Schema（会创建 StructuredOutput 工具）", AcceptsValue = true, Category = "输出")]
    JsonSchema,

    /// <summary>从文件或内联 JSON 加载 flag settings（优先级高于项目/本地设置，低于 managed policy）</summary>
    [CliOption(JccCliArgEnumConstants.Settings, "", "从文件或内联 JSON 加载 flag settings（优先级高于项目/本地设置，低于 managed policy）", AcceptsValue = true, Category = "配置", Example = "jcc --settings ./settings.json -p \"hello\"")]
    Settings,

    /// <summary>输出所有已注册节点列表（诊断用）</summary>
    [CliOption(JccCliArgEnumConstants.DumpNodes, "", "输出所有已注册节点列表（诊断用）", Category = "诊断")]
    DumpNodes,

    /// <summary>输出指定 Profile 的解析结果（诊断用）</summary>
    [CliOption(JccCliArgEnumConstants.DumpProfile, "", "输出指定 Profile 的解析结果（诊断用）", AcceptsValue = true, Category = "诊断", Example = "jcc --dump-profile sdk")]
    DumpProfile,

    /// <summary>指定运行时 Profile（如 base/headless/sdk/ci）</summary>
    [CliOption(JccCliArgEnumConstants.Profile, "", "指定运行时 Profile（如 base/headless/sdk/ci）", AcceptsValue = true, Category = "基础", EnvVar = "JCC_NODE_PROFILE")]
    Profile,
}