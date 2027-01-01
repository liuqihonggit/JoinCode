
namespace JoinCode.ChatCommands;

/// <summary>
/// /effort 命令 — 调整推理力度
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Effort, Description = "调整推理力度", Usage = "/effort [low|medium|high|max|auto|unset]", Category = ChatCommandCategory.Model, ArgumentHint = "[low|medium|high|max|auto|unset]", Examples = ["/effort", "/effort high"])]
[ChatCommandArg("level", Type = "string", Description = "推理力度: low/medium/high/max=固定级别, auto=跟随模型默认, unset=清除覆盖（省略时查看当前）", Enum = new[] { "low", "medium", "high", "max", "auto", "unset" })]
public sealed class EffortCommand : ChatCommandBase {
    // 对齐 TS: COMMON_HELP_ARGS
    // 对齐 TS: current/status 关键字

    /// <summary>
    /// 执行推理力度命令,根据参数显示帮助、当前级别或更新 effort 并持久化
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数与状态栏数据</param>
    /// <returns>表示命令执行结果的任务,始终返回 Continue 以继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context).ToLowerInvariant();
        var statusBar = context.GetCommandServices().StatusBarData;
        var settingsProvider = context.GetCommandServices().ExecutionSettingsProvider;

        // 对齐 TS: help/-h/--help 显示详细帮助
        if (args is "help" or JccCliArgEnumConstants.HelpAlias__h or JccCliArgEnumConstants.Help) {
            ShowHelp();
            return ChatCommandResult.Continue();
        }

        // 对齐 TS: current/status 显示当前effort
        if (string.IsNullOrEmpty(args) || args is "current" or "status") {
            ShowCurrentEffort(statusBar, settingsProvider);
            return ChatCommandResult.Continue();
        }

        // 企业托管策略锁定 → 拒绝所有修改（auto/unset/级别均不可改，持久化也不写）
        if (TryRejectWhenLocked(settingsProvider)) {
            return ChatCommandResult.Continue();
        }

        // 对齐 TS: auto 和 unset 都清除设置
        if (args is "auto" or "unset") {
            UpdateEffort(statusBar, settingsProvider, null);
            var envWarning = GetEnvOverrideWarning();
            TerminalHelper.WriteLine(string.IsNullOrEmpty(envWarning)
                ? "推理力度: auto (使用模型默认级别)"
                : $"推理力度: auto (使用模型默认级别)\n{envWarning}");

            await PersistEffortWithWarningAsync(context, null).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        var effort = EffortLevelHelper.ParseEffortLevel(args) ?? EffortLevelHelper.ParseNumericAlias(args);

        if (effort is null) {
            // 对齐 TS: 无效参数提示
            TerminalHelper.WriteLine($"{TerminalColors.Error}无效参数: {args}。有效选项: low, medium, high, max, auto, unset{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        if (effort == EffortLevel.Max &&
            await DowngradeMaxEffortIfUnsupportedAsync(context, statusBar, settingsProvider).ConfigureAwait(false)) {
            return ChatCommandResult.Continue();
        }

        var description = GetEffortDescription(effort.Value);
        // 对齐 TS: session-only 标记（如果无法持久化则标记为 this session only）
        var sessionOnly = await IsSessionOnlyAsync(context).ConfigureAwait(false);
        var suffix = sessionOnly ? " (仅本次会话)" : "";
        var envWarn = GetEnvOverrideWarning();
        UpdateEffort(statusBar, settingsProvider, effort.Value);
        TerminalHelper.WriteLine($"推理力度: {effort.Value.ToValue()} ({description}){suffix}");
        if (!string.IsNullOrEmpty(envWarn))
            TerminalHelper.WriteLine(envWarn);

        await PersistEffortWithWarningAsync(context, effort).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private async Task<bool> DowngradeMaxEffortIfUnsupportedAsync(
        ChatCommandContext context, StatusBarData? statusBar, IExecutionSettingsProvider? settingsProvider) {
        // max effort 仅限 Opus 级别模型 — 对齐 TS modelSupportsMaxEffort；
        // 目录缺失（精简启动形态）保守降级 high 不抛（TASK065 代理 C 登记 bug：原 [APP002]
        // 未捕获异常传播 REPL — "无法验证 max 支持性即不给 max"与不支持分支同一降级语义）
        var fastModeService = ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService));
        var currentModel = fastModeService?.PrimaryModelId
            ?? Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue())
            ?? "unknown";
        // 全新配置里主模型可能是空串：提示「模型  不支持」会让人以为模型名丢失
        if (string.IsNullOrWhiteSpace(currentModel)) currentModel = "未设置";
        var provider = context.GetCommandServices().WorkflowConfig?.Provider?.Vendor
            ?? Environment.GetEnvironmentVariable(JccEnvVar.Vendor.ToValue())
            ?? VendorKind.OpenAi.ToValue();

        var catalog = ChatCommandBase.GetService<IModelCatalog>(context, typeof(IModelCatalog));
        var supportsMax = catalog is not null && catalog.SupportsMaxEffort(currentModel, provider);
        if (supportsMax) return false;

        // 自动降级为 high — 对齐 TS effortAutoDowngrade
        UpdateEffort(statusBar, settingsProvider, EffortLevel.High);
        TerminalHelper.WriteLine($"{TerminalColors.Warning}模型 {currentModel} 不支持 max effort，已降级为 high{AnsiStyleEnumConstants.Reset}");
        await PersistEffortWithWarningAsync(context, EffortLevel.High).ConfigureAwait(false);
        return true;
    }

    private static bool TryRejectWhenLocked(IExecutionSettingsProvider? settingsProvider) {
        if (settingsProvider?.LockedEffortLevel is not { } lockedEffort) return false;
        TerminalHelper.WriteLine($"{TerminalColors.Warning}推理力度已被企业策略锁定为 {lockedEffort.ToValue()}，不能用 /effort 修改{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    /// <summary>
    /// 对齐 TS: 显示详细帮助文本
    /// </summary>
    private static void ShowHelp() {
        TerminalHelper.WriteLine("用法: /effort [low|medium|high|max|auto|unset]");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("推理力度级别:");
        TerminalHelper.WriteLine("  low    - 快速，简洁实现");
        TerminalHelper.WriteLine("  medium - 平衡，标准测试");
        TerminalHelper.WriteLine("  high   - 全面，广泛测试");
        TerminalHelper.WriteLine("  max    - 最深推理，仅 Opus 级别模型");
        TerminalHelper.WriteLine("  auto   - 使用模型默认级别");
        TerminalHelper.WriteLine("  unset  - 清除自定义设置，恢复默认");
    }

    /// <summary>
    /// 对齐 TS: showCurrentEffort — 显示当前effort级别
    /// </summary>
    private static void ShowCurrentEffort(StatusBarData? statusBar, IExecutionSettingsProvider? settingsProvider) {
        var current = settingsProvider?.EffortLevel ?? statusBar?.EffortLevel ?? EffortLevel.Auto;
        var description = GetEffortDescription(current);
        var envWarning = GetEnvOverrideWarning();
        var lockedSuffix = settingsProvider?.LockedEffortLevel is null ? "" : "（企业策略锁定）";

        if (current == EffortLevel.Auto) {
            TerminalHelper.WriteLine($"当前推理力度: auto ({description}){lockedSuffix}");
        } else {
            TerminalHelper.WriteLine($"当前推理力度: {current.ToValue()} ({description}){lockedSuffix}");
        }

        if (!string.IsNullOrEmpty(envWarning))
            TerminalHelper.WriteLine(envWarning);

        TerminalHelper.WriteLine("使用 /effort low|medium|high|max|auto|unset 调整");
    }

    /// <summary>
    /// 对齐 TS: getEffortEnvOverride — 检查 JCC_EFFORT_LEVEL 环境变量覆盖
    /// </summary>
    private static string GetEnvOverrideWarning() {
        var envValue = Environment.GetEnvironmentVariable(JccEnvVar.EffortLevel.ToValue());
        if (string.IsNullOrEmpty(envValue)) return "";

        return $"{TerminalColors.Warning}环境变量 JCC_EFFORT_LEVEL={envValue} 将覆盖本次会话的 effort 设置{AnsiStyleEnumConstants.Reset}";
    }

    /// <summary>
    /// 对齐 TS: toPersistableEffort — 判断是否为 session-only
    /// </summary>
    private static async Task<bool> IsSessionOnlyAsync(ChatCommandContext context) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        return configService is null;
    }

    /// <summary>持久化 effort；失败时如实提示本次仅内存生效（与 /model 一致的持久化诚实语义）。</summary>
    private static async Task PersistEffortWithWarningAsync(ChatCommandContext context, EffortLevel? effort) {
        if (await PersistEffortAsync(context, effort).ConfigureAwait(false)) return;
        TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task<bool> PersistEffortAsync(ChatCommandContext context, EffortLevel? effort) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) return true;

        if (effort is null or EffortLevel.Auto) {
            // RemoveAsync 的 false 表示「键不存在」是正常态（用户本就没有自定义级别），
            // 只有删除后回读仍存在才是真的没删掉
            if (await configService.RemoveAsync(ConfigKeys.EffortLevel, context.CancellationToken).ConfigureAwait(false)) {
                return true;
            }
            return await configService.GetAsync(ConfigKeys.EffortLevel, context.CancellationToken).ConfigureAwait(false) is null;
        }

        return await configService.SetAsync(ConfigKeys.EffortLevel, effort.Value.ToValue(), context.CancellationToken).ConfigureAwait(false);
    }

    private static void UpdateEffort(StatusBarData? statusBar, IExecutionSettingsProvider? settingsProvider, EffortLevel? level) {
        var effectiveLevel = level ?? EffortLevel.Auto;
        if (statusBar is not null) {
            statusBar.EffortLevel = effectiveLevel;
        }
        if (settingsProvider is not null) {
            settingsProvider.EffortLevel = effectiveLevel;
        }
    }

    private static string GetEffortDescription(EffortLevel level) => level switch {
        EffortLevel.Low => "快速，简洁实现",
        EffortLevel.Medium => "平衡，标准测试",
        EffortLevel.High => "全面，广泛测试",
        EffortLevel.Max => "最深推理，仅 Opus 级别",
        _ => "模型默认级别"
    };
}