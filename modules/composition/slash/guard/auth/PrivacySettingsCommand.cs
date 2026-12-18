
namespace JoinCode.ChatCommands;

/// <summary>
/// /privacy-settings 命令 — 管理隐私设置
/// 支持查看和修改遥测、分析、崩溃报告三项隐私开关
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.PrivacySettings, Description = "管理隐私设置", Usage = "/privacy-settings [show|telemetry on|off|analytics on|off|crash-reports on|off]", Category = ChatCommandCategory.Auth, ArgumentHint = "[show|telemetry|analytics|crash-reports]", Examples = ["/privacy-settings", "/privacy-settings telemetry on", "/privacy-settings telemetry off"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: show=查看当前设置(默认), telemetry=遥测开关, analytics=分析开关, crash-reports=崩溃报告开关", Enum = new[] { "show", "telemetry", "analytics", "crash-reports" }, Default = "show")]
[ChatCommandArg("value", Type = "string", Description = "开关值: on=启用, off=关闭（telemetry/analytics/crash-reports 后必须跟 on 或 off）", Enum = new[] { "on", "off" })]
public sealed class PrivacySettingsCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /privacy-settings 命令 — 查看或修改隐私设置
    /// 无参数或 show 时显示当前设置,telemetry/analytics/crash-reports 后跟 on/off 切换开关
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var rawArgs = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /privacy-settings  |  /privacy-settings telemetry on");
            return ChatCommandResult.Continue();
        }
        var configService = ChatCommandBase.GetService<IConfigurationService>(context);
        var args = rawArgs.ToLowerInvariant();

        if (string.IsNullOrEmpty(args) || args is "show") {
            var telemetry = await GetSettingAsync(configService, "privacy.telemetry", "off", context.CancellationToken).ConfigureAwait(false);
            var analytics = await GetSettingAsync(configService, "privacy.analytics", "off", context.CancellationToken).ConfigureAwait(false);
            var crashReports = await GetSettingAsync(configService, "privacy.crashReports", "off", context.CancellationToken).ConfigureAwait(false);

            TerminalHelper.WriteLine("隐私设置:");
            TerminalHelper.WriteLine($"  遥测:     {(telemetry == "on" ? "已启用" : "未启用")}");
            TerminalHelper.WriteLine($"  分析:     {(analytics == "on" ? "已启用" : "未启用")}");
            TerminalHelper.WriteLine($"  崩溃报告: {(crashReports == "on" ? "已启用" : "未启用")}");
            TerminalHelper.WriteLine("修改: /privacy-settings telemetry on|off（analytics、crash-reports 同理）");
        } else if (args.StartsWith("show ", StringComparison.Ordinal)) {
            // show 是只读子命令，不能把 "show extra" 当成某个未知设置名
            TerminalHelper.WriteLine("用法: /privacy-settings show");
        } else if (ChatCommandBase.TryTakeSubCommand(args, "telemetry", out var telemetryValue)) {
            // 边界匹配：旧 StartsWith 让 /privacy-settings telemetryon 命中 telemetry + on，拼错也把遥测打开
            await SetPrivacySettingAsync(configService, "privacy.telemetry", "遥测", "telemetry", telemetryValue, context.CancellationToken).ConfigureAwait(false);
        } else if (ChatCommandBase.TryTakeSubCommand(args, "analytics", out var analyticsValue)) {
            await SetPrivacySettingAsync(configService, "privacy.analytics", "分析", "analytics", analyticsValue, context.CancellationToken).ConfigureAwait(false);
        } else if (ChatCommandBase.TryTakeSubCommand(args, "crash-reports", out var crashValue)) {
            await SetPrivacySettingAsync(configService, "privacy.crashReports", "崩溃报告", "crash-reports", crashValue, context.CancellationToken).ConfigureAwait(false);
        } else {
            TerminalHelper.WriteLine($"未知设置: {args}");
            TerminalHelper.WriteLine("支持: telemetry, analytics, crash-reports");
            TerminalHelper.WriteLine("用法: /privacy-settings <设置名> on|off，或 /privacy-settings show 查看当前值");
        }

        return ChatCommandResult.Continue();
    }

    private static async Task<string> GetSettingAsync(IConfigurationService? configService, string key, string defaultValue, CancellationToken ct) {
        if (configService is null) return defaultValue;
        var value = await configService.GetAsync(key, ct).ConfigureAwait(false);
        return value ?? defaultValue;
    }

    private static async Task SetPrivacySettingAsync(IConfigurationService? configService, string key, string label, string commandName, string subArgs, CancellationToken ct) {
        if (subArgs is not ("on" or "off")) {
            // 用法里的设置名必须是用户实际能敲的命令名：crashReports 只存在于配置键里，
            // 用户照抄会得到「未知设置」。
            TerminalHelper.WriteLine($"用法: /privacy-settings {commandName} on|off");
            return;
        }

        var saved = true;
        if (configService is not null)
            saved = await configService.SetAsync(key, subArgs, ct).ConfigureAwait(false);

        if (!saved) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}隐私设置保存失败: {label}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine($"{label}: {(subArgs == "on" ? "已启用" : "已禁用")}");
    }
}