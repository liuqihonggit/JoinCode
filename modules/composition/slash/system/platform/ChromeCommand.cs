
namespace JoinCode.ChatCommands;

/// <summary>
/// /chrome 命令 — 对齐 TS chrome/
/// TS 使用 CDP 协议 + Chrome DevTools 进行浏览器自动化
/// 对齐内容：connect+disconnect+install+toggle+status
/// 架构差异：TS 有 React 交互式浏览器控制面板，C# 为命令行操作
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Chrome, Description = "Chrome 浏览器集成", Usage = "/chrome [connect|disconnect|install|toggle|status]", Category = ChatCommandCategory.Platform, ArgumentHint = "connect|disconnect|install|toggle|status", IsHidden = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: status=查看连接状态, connect=连接浏览器, disconnect=断开, install=安装集成, toggle=切换开关", Enum = new[] { "connect", "disconnect", "install", "toggle", "status" })]
public sealed class ChromeCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /chrome 命令 — 根据子参数分发连接、断开、安装、切换、状态操作
    /// </summary>
    /// <param name="context">命令执行上下文，包含参数、会话 ID、取消令牌等</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var arg = ChatCommandBase.Unquote(GetNormalizedArgs(context)).Trim().ToLowerInvariant();
        if (ChatCommandBase.IsHelpFlag(arg)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("可用操作: connect, disconnect, install, toggle, status");
            return ChatCommandResult.Continue();
        }

        var chromeService = ChatCommandBase.GetService<IChromeIntegrationService>(context);

        if (chromeService is null)
            return ChatCommandResult.Continue();

        switch (arg) {
            case PlatformActionEnumConstants.Connect:
            case "c":
            await HandleConnectionAsync(chromeService, ToggleAction.On).ConfigureAwait(false);
            break;
            case PlatformActionEnumConstants.Disconnect:
            case "d":
            await HandleConnectionAsync(chromeService, ToggleAction.Off).ConfigureAwait(false);
            break;
            case PlatformActionEnumConstants.Install:
            case "i":
            await HandleInstallAsync(chromeService).ConfigureAwait(false);
            break;
            case PlatformActionEnumConstants.Toggle:
            case "t":
            await HandleToggleAsync(chromeService).ConfigureAwait(false);
            break;
            case PlatformActionEnumConstants.Status:
            case "s":
            case null:
            case "":
            HandleStatus(chromeService);
            break;
            default:
            TerminalHelper.WriteLine($"未知参数: {arg}");
            TerminalHelper.WriteLine("用法: /chrome [connect|disconnect|install|toggle|status]");
            break;
        }

        return ChatCommandResult.Continue();
    }

    private static async Task HandleConnectionAsync(IChromeIntegrationService chromeService, ToggleAction action) {
        if (action == ToggleAction.On) {
            if (!chromeService.IsExtensionInstalled) {
                TerminalHelper.WriteLine("Chrome 扩展未检测到，请先安装: /chrome install");
                return;
            }

            var connected = await chromeService.ConnectAsync().ConfigureAwait(false);
            TerminalHelper.WriteLine(connected ? "Chrome 扩展已连接" : "Chrome 扩展连接失败");
        } else {
            await chromeService.DisconnectAsync().ConfigureAwait(false);
            TerminalHelper.WriteLine("Chrome 扩展已断开");
        }
    }

    private static async Task HandleInstallAsync(IChromeIntegrationService chromeService) {
        TerminalHelper.WriteLine("正在打开 Chrome 扩展安装页面...");
        await chromeService.OpenExtensionPageAsync().ConfigureAwait(false);
        TerminalHelper.WriteLine("安装完成后，使用 /chrome connect 连接");
    }

    private static async Task HandleToggleAsync(IChromeIntegrationService chromeService) {
        var enabled = await chromeService.ToggleDefaultEnabledAsync().ConfigureAwait(false);
        TerminalHelper.WriteLine($"Chrome 默认启用: {(enabled ? "是" : "否")}");
    }

    private static void HandleStatus(IChromeIntegrationService chromeService) {
        TerminalHelper.WriteLine("Chrome 集成状态:");
        TerminalHelper.WriteLine($"  扩展: {(chromeService.IsExtensionInstalled ? "已安装" : "未安装")}");
        TerminalHelper.WriteLine($"  连接: {(chromeService.IsConnected ? "已连接" : "未连接")}");
        TerminalHelper.WriteLine($"  默认启用: {(chromeService.IsDefaultEnabled ? "是" : "否")}");
    }
}