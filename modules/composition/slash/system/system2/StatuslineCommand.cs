
namespace JoinCode.ChatCommands;

/// <summary>
/// /statusline 命令 — 对齐 TS statusline.tsx
/// TS 使用 React StatusBar 组件，C# 使用 IConfigurationService 配置
/// 对齐内容：on+off+format 状态栏控制
/// 架构差异：TS 有 React 实时渲染，C# 为配置驱动
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Statusline, Description = "切换状态栏显示", Usage = "/statusline [on|off|format|align]", Category = ChatCommandCategory.System, ArgumentHint = "[on|off|format|align]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "状态栏操作", Enum = new[] { "on", "enable", "off", "disable", "format", "align" })]
[ChatCommandArg("template", Type = "string", Description = "format 操作时的模板（变量: {model} {tokens} {cost} {mode} {time} {cwd} {branch} {context} {context_used}）")]
[ChatCommandArg("value", Type = "string", Description = "align 操作时的对齐方式", Enum = new[] { "left", "center", "right", "spread" })]
public sealed class StatuslineCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /statusline 命令 — 根据子参数切换状态栏启用状态或设置格式模板
    /// </summary>
    /// <param name="context">命令执行上下文，包含参数、取消令牌等</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var configService = ChatCommandBase.GetService<IConfigurationService>(context);
        var rawArgs = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(rawArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("子命令: on 启用 · off 禁用 · format <template> 设置模板（省略模板查看当前格式） · align <left|center|right|spread> 设置对齐方式");
            TerminalHelper.WriteLine($"format 可用变量: {FormatVariableList}");
            return ChatCommandResult.Continue();
        }
        // 只归一子命令用于匹配 —— 模板是用户字面文本，不能随 ToLowerInvariant 被改写
        var args = rawArgs.ToLowerInvariant();

        if (args is "on" or "enable") {
            if (!await TrySaveAsync(configService, "statusline.enabled", "true", "启用", context.CancellationToken).ConfigureAwait(false))
                return ChatCommandResult.Continue();
            TerminalHelper.WriteLine("状态栏: 已启用");
        } else if (args is "off" or "disable") {
            if (!await TrySaveAsync(configService, "statusline.enabled", "false", "禁用", context.CancellationToken).ConfigureAwait(false))
                return ChatCommandResult.Continue();
            TerminalHelper.WriteLine("状态栏: 已禁用");
        } else if (args == "format" || args.StartsWith("format ", StringComparison.Ordinal)) {
            var formatValue = ChatCommandBase.Unquote(rawArgs["format".Length..].Trim());
            await HandleFormatAsync(configService, formatValue, context.CancellationToken).ConfigureAwait(false);
        } else if (ChatCommandBase.TryTakeSubCommand(args, "align", out var alignValue)) {
            await HandleAlignAsync(configService, alignValue, context.CancellationToken).ConfigureAwait(false);
        } else if (!string.IsNullOrEmpty(args)) {
            // 拼错的子命令不能静默显示状态（例如 formatting 曾被当成 format + 模板）
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        } else {
            var enabled = await GetSettingAsync(configService, "statusline.enabled", "true", context.CancellationToken).ConfigureAwait(false);
            var format = configService is not null
                ? await configService.GetAsync("statusline.format", context.CancellationToken).ConfigureAwait(false)
                : null;
            var align = await GetSettingAsync(configService, "statusline.align", "right", context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"状态栏: {(enabled == "true" ? "已启用" : "已禁用")}");
            if (format is not null)
                TerminalHelper.WriteLine($"  格式: {format}");
            TerminalHelper.WriteLine($"  对齐: {NormalizeAlign(align)}");
            TerminalHelper.NewLine();
            TerminalHelper.WriteLine("使用 /statusline on|off 切换状态栏");
            TerminalHelper.WriteLine("使用 /statusline format <template> 设置格式");
            TerminalHelper.WriteLine("使用 /statusline align <left|center|right|spread> 设置对齐方式");
        }

        return ChatCommandResult.Continue();
    }

    private static async Task HandleFormatAsync(IConfigurationService? configService, string formatValue, CancellationToken ct) {
        if (ChatCommandBase.IsHelpFlag(formatValue)) {
            TerminalHelper.WriteLine("用法: /statusline format <template>");
            TerminalHelper.WriteLine($"  可用变量: {FormatVariableList}");
            return;
        }

        if (string.IsNullOrEmpty(formatValue)) {
            var currentFormat = configService is not null
                ? await configService.GetAsync("statusline.format", ct).ConfigureAwait(false)
                : null;
            TerminalHelper.WriteLine($"当前状态栏格式: {currentFormat ?? "(默认)"}");
            TerminalHelper.WriteLine("用法: /statusline format <template>");
            TerminalHelper.WriteLine("  可用变量: {model}, {tokens}, {cost}, {mode}, {time}, {cwd}, {branch}, {context}, {context_used}");
            return;
        }

        // 拼错的 {bogus} 会被原样写进配置，运行时只能显示成字面量或空 —— 用户以为模板生效了
        if (FindUnsupportedPlaceholder(formatValue) is { } unsupported) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知变量: {unsupported}。可用变量: {FormatVariableList}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (await TrySaveAsync(configService, "statusline.format", formatValue, "格式", ct).ConfigureAwait(false)) {
            TerminalHelper.WriteLine($"状态栏格式: {formatValue}");

            // 状态栏关着时改格式，屏幕上不会有任何变化 —— 不说明的话用户会以为模板没生效
            var enabled = await GetSettingAsync(configService, "statusline.enabled", "true", ct).ConfigureAwait(false);
            if (enabled != "true")
                TerminalHelper.WriteLine($"{TerminalColors.Muted}状态栏当前已禁用，格式已保存；/statusline on 后生效{AnsiStyleEnumConstants.Reset}");
        }
    }

    private const string FormatVariableList = "{model}, {tokens}, {cost}, {mode}, {time}, {cwd}, {branch}, {context}, {context_used}";

    /// <summary>align 允许取值（与设置键 statusline.align Options 同源；非法值读侧回退 right）。</summary>
    private static readonly string[] AllowedAligns = ["left", "center", "right", "spread"];

    private static readonly string[] AllowedFormatVariables = ["model", "tokens", "cost", "mode", "time", "cwd", "branch", "context", "context_used"];

    /// <summary>对齐取值归一化；null/空/非法回退 right（与 TUI 读侧 StatusLineRowLayout.Parse 同口径）。</summary>
    private static string NormalizeAlign(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "left" => "left",
        "center" => "center",
        "spread" => "spread",
        _ => "right",
    };

    private static async Task HandleAlignAsync(IConfigurationService? configService, string alignValue, CancellationToken ct) {
        if (ChatCommandBase.IsHelpFlag(alignValue)) {
            TerminalHelper.WriteLine("用法: /statusline align <left|center|right|spread>");
            return;
        }

        if (string.IsNullOrEmpty(alignValue)) {
            var current = await GetSettingAsync(configService, "statusline.align", "right", ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"当前对齐方式: {NormalizeAlign(current)}");
            TerminalHelper.WriteLine("用法: /statusline align <left|center|right|spread>");
            return;
        }

        if (!AllowedAligns.Contains(alignValue, StringComparer.OrdinalIgnoreCase)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知对齐方式: {alignValue}。允许: {string.Join("/", AllowedAligns)}{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var normalized = NormalizeAlign(alignValue);
        if (await TrySaveAsync(configService, "statusline.align", normalized, "对齐方式", ct).ConfigureAwait(false)) {
            TerminalHelper.WriteLine($"状态栏对齐: {normalized}");
        }
    }

    /// <summary>找出模板里第一个不受支持的占位符；未闭合的 `{` 同样算错误。</summary>
    private static string? FindUnsupportedPlaceholder(string format) {
        var index = 0;
        while ((index = format.IndexOf('{', index)) >= 0) {
            var end = format.IndexOf('}', index + 1);
            if (end < 0) return format[index..];

            var name = format[(index + 1)..end];
            if (!AllowedFormatVariables.Contains(name, StringComparer.OrdinalIgnoreCase))
                return "{" + name + "}";

            index = end + 1;
        }
        return null;
    }

    /// <summary>写入并确认结果 — 保存失败必须告知，不能只看内存态就报已生效。</summary>
    private static async Task<bool> TrySaveAsync(IConfigurationService? configService, string key, string value, string action, CancellationToken ct) {
        var saved = true;
        if (configService is not null)
            saved = await configService.SetAsync(key, value, ct).ConfigureAwait(false);
        if (saved) return true;

        TerminalHelper.WriteLine($"{TerminalColors.Error}状态栏{action}保存失败{AnsiStyleEnumConstants.Reset}");
        return false;
    }

    private static async Task<string> GetSettingAsync(IConfigurationService? configService, string key, string defaultValue, CancellationToken ct) {
        if (configService is null) return defaultValue;
        var value = await configService.GetAsync(key, ct).ConfigureAwait(false);
        return value ?? defaultValue;
    }
}