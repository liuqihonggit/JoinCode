namespace JoinCode.ChatCommands;

/// <summary>
/// /compaction 命令 — 查看/切换上下文压缩策略，并开关模型主动压缩。
/// <para>策略（三选一，默认 claude-code）：claude-code = 每轮微压缩旧工具结果 + 阈值单次摘要；
/// map-reduce = 分块摘要 + map 索引 + recall_map 按需检索；handoff = 摘要 + 硬切窗口 + 档案检索。
/// 模型主动压缩（/compaction model on|off）与策略正交：开启后模型可通过 slash_call 主动触发 /compact。</para>
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Compaction,
    Description = "查看或切换上下文压缩策略（默认 claude-code：多轮微压缩+摘要）与模型主动压缩",
    Usage = "/compaction [status|mode <claude-code|map-reduce|handoff>|model <on|off>]",
    Aliases = ["compact-mode"],
    ArgumentHint = "[status|mode <claude-code|map-reduce|handoff>|model <on|off>]",
    Examples = ["/compaction", "/compaction mode claude-code", "/compaction mode map-reduce", "/compaction mode handoff", "/compaction model on"],
    Category = ChatCommandCategory.Config,
    IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: status=查看当前压缩配置(默认), mode=切换压缩策略, model=允许/禁止模型主动压缩", Enum = ["status", "mode", "model"])]
[ChatCommandArg("value", Type = "string", Description = "mode 的值: claude-code（默认）|map-reduce|handoff；model 的值: on|off")]
public sealed class CompactionCommand : ChatCommandBase {
    /// <summary>命令名称。</summary>
    public override string Name => ChatCommandNameEnumConstants.Compaction;
    /// <summary>命令描述。</summary>
    public override string Description => "查看或切换上下文压缩策略（默认 claude-code：多轮微压缩+摘要）与模型主动压缩";
    /// <summary>命令用法。</summary>
    public override string Usage => "/compaction [status|mode <claude-code|map-reduce|handoff>|model <on|off>]";
    /// <summary>命令别名。</summary>
    public override string[] Aliases => ["compact-mode"];
    /// <summary>参数提示。</summary>
    public override string ArgumentHint => "[status|mode <claude-code|map-reduce|handoff>|model <on|off>]";

    /// <summary>执行 /compaction：查看状态或切换策略/模型主动压缩开关。</summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>表示异步操作的任务；始终继续会话。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            PrintUsage();
            return ChatCommandResult.Continue();
        }
        var action = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        switch (action) {
            case "status":
                PrintStatus();
                break;
            case "mode":
                await SetModeAsync(context, args).ConfigureAwait(false);
                break;
            case "model":
                await SetModelAsync(context, args).ConfigureAwait(false);
                break;
            default:
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {args[0]}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
                break;
        }
        return ChatCommandResult.Continue();
    }

    private static void PrintUsage() {
        TerminalHelper.WriteLine("用法: /compaction [status|mode <claude-code|map-reduce|handoff>|model <on|off>]");
        TerminalHelper.WriteLine("策略（三选一）:");
        TerminalHelper.WriteLine("  claude-code  默认：多轮微压缩（清理旧工具结果）+ 阈值单次结构化摘要");
        TerminalHelper.WriteLine("  map-reduce   MapReduce 分块摘要 + map 索引 + recall_map 按需检索");
        TerminalHelper.WriteLine("  handoff      摘要 + 硬切窗口 + 档案检索");
        TerminalHelper.WriteLine("模型主动压缩: /compaction model on|off（与策略正交，开启后模型可用 slash_call 触发 /compact）");
    }

    private static void PrintStatus() {
        var configured = JccCompactionRuntime.StrategyValue;
        var effective = EffectiveValue();
        var overrideNote = EnvOverrideNote();
        TerminalHelper.WriteLine($"压缩策略: {configured}（用户配置；当前生效: {effective}{overrideNote}）");
        TerminalHelper.WriteLine($"当前管线: {CompactionPlanCatalog.ForStrategy(JccCompactionMode.EffectiveStrategy).ChainText}");
        TerminalHelper.WriteLine($"模型主动压缩: {(JccCompactionRuntime.ModelProactive ? "开启" : "关闭")}（/compaction model on|off）");
        TerminalHelper.WriteLine("可选策略: claude-code（默认，多轮微压缩+摘要）| map-reduce（分块摘要+按需检索）| handoff（摘要+硬切窗口）");
        TerminalHelper.WriteLine("切换: /compaction mode <claude-code|map-reduce|handoff>");
    }

    private static async Task SetModeAsync(ChatCommandContext context, string[] args) {
        if (args.Length != 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /compaction mode <claude-code|map-reduce|handoff>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (!JccCompactionRuntime.TryParseStrategy(args[1], out var strategy)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知压缩策略: {args[1]}（可选: claude-code/map-reduce/handoff）{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var canonical = JccCompactionRuntime.NormalizeStrategyValue(args[1]);
        JccCompactionRuntime.SetStrategy(strategy);
        if (context.GetCommandServices().WorkflowConfig is { } workflow) {
            workflow.CompactionMode = canonical;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Success}压缩策略已切换: {canonical}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"当前生效: {EffectiveValue()}{EnvOverrideNote()}");
        await PersistAsync(context, ConfigKeys.CompactionMode, canonical).ConfigureAwait(false);
    }

    private static async Task SetModelAsync(ChatCommandContext context, string[] args) {
        if (args.Length != 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /compaction model <on|off>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        var raw = args[1].Trim().ToLowerInvariant();
        bool enabled;
        if (raw is "on" or "true" or "1" or "enable")
            enabled = true;
        else if (raw is "off" or "false" or "0" or "disable")
            enabled = false;
        else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知取值: {args[1]}（可选: on/off）{AnsiStyleEnumConstants.Reset}");
            return;
        }
        JccCompactionRuntime.SetModelProactive(enabled);
        if (context.GetCommandServices().WorkflowConfig is { } workflow) {
            workflow.CompactionModelProactive = enabled;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Success}模型主动压缩: {(enabled ? "开启" : "关闭")}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine(enabled
            ? "模型可通过 slash_call 主动触发 /compact（回合末在当前会话执行）。"
            : "模型不再看到 slash_call 入口。");
        await PersistAsync(context, ConfigKeys.CompactionModelProactive, enabled ? "true" : "false").ConfigureAwait(false);
    }

    private static async Task PersistAsync(ChatCommandContext context, string key, string value) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) return;
        if (await configService.SetAsync(key, value, context.CancellationToken).ConfigureAwait(false)) return;
        TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
    }

    private static string EffectiveValue() => JccCompactionMode.EffectiveStrategy switch {
        CompactionStrategy.MapReduce => "map-reduce",
        CompactionStrategy.Handoff => "handoff",
        _ => "claude-code",
    };

    private static string EnvOverrideNote() {
        if (JccAiContextMapMode.EnvMapFoldEnabled) return "（环境变量 ContextMapFold 实验开关覆盖）";
        if (JccContextHandoffMode.EnvEnabled) return "（环境变量 ContextHandoff 实验开关覆盖）";
        return string.Empty;
    }
}
