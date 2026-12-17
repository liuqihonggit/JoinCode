
namespace JoinCode.ChatCommands;

/// <summary>
/// /fast 命令 — 切换快速模式(使用更小/更快的模型)
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Fast, Description = "切换快速模式（使用更小/更快的模型）", Usage = "/fast [on|off]", Category = ChatCommandCategory.Model, Examples = ["/fast", "/fast on"])]
[ChatCommandArg("state", Type = "string", Description = "开关状态: on=启用快速模式（需先设置主模型）, off=关闭（省略时查看当前状态）", Enum = new[] { "on", "off" })]
public sealed class FastCommand : ToggleCommandBase {
    /// <summary>命令名称</summary>
    public override string Name => ChatCommandNameEnumConstants.Fast;
    /// <summary>命令描述</summary>
    public override string Description => "切换快速模式（使用更小/更快的模型）";
    /// <summary>命令用法</summary>
    public override string Usage => "/fast [on|off]";

    /// <summary>
    /// 解析开关动作,支持 enable/disable/1/0 以及 on/off 别名
    /// </summary>
    /// <param name="args">用户输入的参数</param>
    /// <returns>解析得到的开关动作,无法识别时返回 null</returns>
    protected override ToggleAction? ResolveToggleAction(string args) {
        var lower = args.ToLowerInvariant();
        return lower switch {
            "enable" or "1" => ToggleAction.On,
            "disable" or "0" => ToggleAction.Off,
            _ => ToggleActionExtensions.FromValue(args),
        };
    }

    /// <summary>无参数时的默认动作 — 显示当前状态</summary>
    protected override ToggleNullAction NullAction => ToggleNullAction.Status;

    /// <summary>on/off 分支已自行输出回执，不再叠加状态块（避免两行措辞冲突）。</summary>
    protected override bool PrintStatusAfterAction => false;

    /// <summary>
    /// 未知参数（/fast bogus）不能静默当成「查看状态」——用户会以为快速模式已切换。
    /// </summary>
    /// <returns>true 继续打印状态；参数被拒绝时 false。</returns>
    protected override Task<bool> OnDefaultAsync(ChatCommandContext context, string args) {
        if (!string.IsNullOrWhiteSpace(args)) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}未知参数: {args}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"用法: {Usage}");
            return Task.FromResult(false);
        }
        return Task.FromResult(true);
    }

    /// <summary>
    /// 启用快速模式,激活 FastModeService 或设置 WorkflowConfig.FastMode 标志
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>表示启用操作的任务</returns>
    protected override async Task OnEnabledAsync(ChatCommandContext context) {
        var fastModeService = GetService<IFastModeService>(context, typeof(IFastModeService));
        var config = context.GetCommandServices().WorkflowConfig;

        // 没有主模型时打开快速模式只会得到「已启用 (使用 )」—— 请求侧仍然没有模型可用
        if (fastModeService is not null && string.IsNullOrWhiteSpace(fastModeService.PrimaryModelId)) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}快速模式需要先设置主模型：/model <model-id>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        // 请求侧每轮读 WorkflowConfig.FastMode（ChatOptionsFactory → ExecutionSettingsProvider.FastMode），
        // 所以必须原地改这个实例：`config with { FastMode = true }` 只是换了命令上下文里的拷贝，
        // 请求层拿的还是旧值（与 /model、/vendor 同一个坑，TASK150）。
        if (config is not null) {
            config.FastMode = true;
        }
        fastModeService?.Activate();

        var fastModel = fastModeService?.FastModelId ?? "fast model";
        TerminalHelper.WriteLine($"快速模式: 已启用 (使用 {FastModeLabel(fastModel)})");

        await PersistFastModeAsync(context, enabled: true).ConfigureAwait(false);
    }

    /// <summary>
    /// 禁用快速模式,停用 FastModeService 或清除 WorkflowConfig.FastMode 标志
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>表示禁用操作的任务</returns>
    protected override async Task OnDisabledAsync(ChatCommandContext context) {
        var fastModeService = GetService<IFastModeService>(context, typeof(IFastModeService));
        var config = context.GetCommandServices().WorkflowConfig;

        // 同上：请求侧只认 WorkflowConfig.FastMode，原地改才真正回到主模型。
        if (config is not null) {
            config.FastMode = false;
        }
        fastModeService?.Deactivate();

        var primaryModel = string.IsNullOrWhiteSpace(fastModeService?.PrimaryModelId) ? "primary model" : fastModeService.PrimaryModelId;
        TerminalHelper.WriteLine($"快速模式: 已禁用 (使用 {primaryModel})");

        await PersistFastModeAsync(context, enabled: false).ConfigureAwait(false);
    }

    /// <summary>持久化 fastMode —— 启动装配会读 settings.Current.FastMode，只改内存会导致重启丢失。</summary>
    private static async Task PersistFastModeAsync(ChatCommandContext context, bool enabled) {
        var configService = GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) return;

        if (await configService.SetAsync(ConfigKeys.FastMode, enabled ? "true" : "false", context.CancellationToken).ConfigureAwait(false)) {
            return;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 输出快速模式当前状态,包括是否启用与当前使用的模型
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>表示状态输出操作的任务</returns>
    protected override Task PrintStatusAsync(ChatCommandContext context) {
        var fastModeService = GetService<IFastModeService>(context, typeof(IFastModeService));
        var config = context.GetCommandServices().WorkflowConfig;
        var isFast = fastModeService?.IsFastModeActive ?? config?.FastMode ?? false;
        var currentModel = isFast
            ? FastModeLabel(fastModeService?.FastModelId)
            : FastModeLabel(fastModeService?.PrimaryModelId);
        TerminalHelper.WriteLine($"快速模式: {(isFast ? "已启用" : "已禁用")} (当前模型: {currentModel})");
        if (string.IsNullOrWhiteSpace(fastModeService?.PrimaryModelId)) {
            // 没主模型时 /fast on 只会被 OnEnabledAsync 挡回来，先给真正的下一步
            TerminalHelper.WriteLine("先设置主模型: /model <model-id>；之后再 /fast on");
        } else {
            TerminalHelper.WriteLine("使用 /fast on 启用，/fast off 禁用");
        }

        return Task.CompletedTask;
    }

    /// <summary>空模型 id（未配置）不能打印成空白括号。</summary>
    private static string FastModeLabel(string? modelId) => string.IsNullOrWhiteSpace(modelId) ? "未设置" : modelId;
}