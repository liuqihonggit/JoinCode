namespace JoinCode.Abstractions.Utils;

/// <summary>
/// CLI 参数名枚举 — [EnumValue] 由 EnumMetadataGenerator 自动生成 JccCliArgEnumConstants + JccCliArgExtensions
/// 第一个 [EnumValue] 为主值（长名），后续为别名（短名），FromValue 均可匹配
/// 所有 CLI 参数名字符串的唯一数据源，CliArg/BridgeCliArg/DreamCliArg 的 [CliOption] 引用此常量
/// </summary>
public enum JccCliArg {
    [EnumValue("--help")]
    [EnumValue("-h")]
    Help,

    [EnumValue("--version")]
    [EnumValue("-v")]
    Version,

    [EnumValue("--pipe")]
    Pipe,

    [EnumValue("--prompt")]
    [EnumValue("-p")]
    Prompt,

    [EnumValue("--file")]
    PromptFile,

    [EnumValue("--model")]
    [EnumValue("-m")]
    Model,

    [EnumValue("--vendor")]
    Vendor,

    [EnumValue("--effort")]
    Effort,

    [EnumValue("--verbosity")]
    Verbosity,

    [EnumValue("--reasoning-summary")]
    ReasoningSummary,

    [EnumValue("--non-interactive")]
    NonInteractive,

    [EnumValue("--no-confirm")]
    NoConfirm,

    [EnumValue("--trust")]
    Trust,

    [EnumValue("--force-interactive")]
    ForceInteractive,

    [EnumValue("--await")]
    Await,

    [EnumValue("--debuglog")]
    [EnumValue("-d")]
    DebugLog,

    [EnumValue("--continue")]
    [EnumValue("-c")]
    Continue,

    [EnumValue("--resume")]
    [EnumValue("-r")]
    Resume,

    [EnumValue("--permission-mode")]
    PermissionMode,

    [EnumValue("--bypass")]
    DangerouslySkipPermissions,

    [EnumValue("--allowed-tools")]
    AllowedTools,

    [EnumValue("--disallowed-tools")]
    DisallowedTools,

    [EnumValue("--system-prompt")]
    SystemPrompt,

    [EnumValue("--append-system-prompt")]
    AppendSystemPrompt,

    [EnumValue("--json")]
    Json,

    [EnumValue("--format")]
    Format,

    [EnumValue("--dry-run")]
    DryRun,

    [EnumValue("--yes")]
    [EnumValue("-y")]
    Yes,

    [EnumValue("--force")]
    [EnumValue("-f")]
    Force,

    [EnumValue("--quiet")]
    [EnumValue("-q")]
    Quiet,

    [EnumValue("--include-partial-messages")]
    IncludePartialMessages,

    [EnumValue("--json-schema")]
    JsonSchema,

    [EnumValue("--print")]
    Print,

    [EnumValue("--sdk-url")]
    SdkUrl,

    [EnumValue("--input-format")]
    InputFormat,

    [EnumValue("--output-format")]
    OutputFormat,

    [EnumValue("--replay-user-messages")]
    ReplayUserMessages,

    [EnumValue("--sandbox")]
    Sandbox,

    [EnumValue("--no-sandbox")]
    NoSandbox,

    [EnumValue("--debug-file")]
    DebugFile,

    [EnumValue("--session-timeout")]
    SessionTimeout,

    [EnumValue("--name")]
    Name,

    [EnumValue("--spawn")]
    Spawn,

    [EnumValue("--capacity")]
    Capacity,

    [EnumValue("--create-session-in-dir")]
    CreateSessionInDir,

    [EnumValue("--no-create-session-in-dir")]
    NoCreateSessionInDir,

    [EnumValue("--session-id")]
    SessionId,

    [EnumValue("--project")]
    [EnumValue("-p")]
    Project,

    [EnumValue("--args-file")]
    ArgsFile,

    [EnumValue("--args-stdin")]
    ArgsStdin,

    [EnumValue("--category")]
    Category,

    [EnumValue("--transport")]
    Transport,

    [EnumValue("--port")]
    Port,

    [EnumValue("--host")]
    Host,

    [EnumValue("--token")]
    Token,

    [EnumValue("--settings")]
    Settings,

    [EnumValue("--dump-nodes")]
    DumpNodes,

    [EnumValue("--dump-profile")]
    DumpProfile,

    [EnumValue("--profile")]
    Profile,
}