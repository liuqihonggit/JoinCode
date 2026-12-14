namespace JoinCode.ChatCommands;

/// <summary>
/// /vim 命令 — 切换 Vim 输入模式
/// 支持显式 on/off、无参数时的 toggle 切换以及 status 查询当前编辑模式
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Vim, Description = "切换 Vim 输入模式（无参数时切换）", Usage = "/vim [on|off]", Category = ChatCommandCategory.Config, IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "Vim 模式动作，省略时切换", Enum = new[] { "on", "off" })]
public sealed class VimCommand : ToggleCommandBase {
    /// <summary>
    /// 获取命令名称
    /// </summary>
    public override string Name => ChatCommandNameEnumConstants.Vim;

    /// <summary>
    /// 获取命令描述
    /// </summary>
    public override string Description => "切换 Vim 输入模式（无参数时切换）";

    /// <summary>
    /// 获取命令用法
    /// </summary>
    public override string Usage => "/vim [on|off]";

    /// <summary>
    /// 从参数解析切换动作 — 支持 enable/disable 别名及 on/off 标准值
    /// </summary>
    /// <param name="args">原始参数字符串</param>
    /// <returns>解析得到的切换动作,无法解析时返回 null</returns>
    protected override ToggleAction? ResolveToggleAction(string args) {
        var lower = args.ToLowerInvariant();
        return lower switch {
            "enable" => ToggleAction.On,
            "disable" => ToggleAction.Off,
            _ => ToggleActionExtensions.FromValue(args),
        };
    }

    /// <summary>
    /// 默认分支 — "status" 参数仅显示当前编辑模式不切换(基类 default 分支按 NullAction=Toggle
    /// 会误触发切换,因空参数语义为 toggle 故经此处按 args 区分而非覆写 NullAction)
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <param name="args">原始参数字符串</param>
    /// <returns>true 继续打印状态；参数被拒绝时 false。</returns>
    protected override async Task<bool> OnDefaultAsync(ChatCommandContext context, string args) {
        var action = ResolveToggleAction(args);
        if (action == ToggleAction.Status) {
            await ShowCurrentModeAsync(context).ConfigureAwait(false);
            return false; // 编辑模式已单独打印，不再重复状态块
        }

        // 拼错参数不能静默当成 toggle —— 无参才切换，未知参数给用法
        if (action is null && !string.IsNullOrWhiteSpace(args)) {
            TerminalHelper.WriteLine($"未知参数: {args}");
            TerminalHelper.WriteLine($"用法: {Usage}，或不带参数切换");
            return false;
        }

        return await base.OnDefaultAsync(context, args).ConfigureAwait(false);
    }

    /// <summary>
    /// 显示当前编辑模式 — 读取 IEditorModeService 当前模式并输出,不触发引擎启停与模式切换
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>表示异步操作完成的任务</returns>
    private async Task ShowCurrentModeAsync(ChatCommandContext context) {
        var currentMode = await GetCurrentModeAsync(context).ConfigureAwait(false);
        var modeLabel = currentMode == EditorMode.Vim ? "Vim" : "Normal (标准 readline 键绑定)";

        TerminalHelper.WriteLine($"编辑模式: {modeLabel}");
    }

    /// <summary>
    /// 读取当前编辑模式 — 服务缺失时按 Normal 默认
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>当前编辑模式</returns>
    private async Task<EditorMode> GetCurrentModeAsync(ChatCommandContext context) {
        var editorModeService = GetOptionalService<IEditorModeService>(context);
        return editorModeService is not null
            ? await editorModeService.GetCurrentModeAsync().ConfigureAwait(false)
            : EditorMode.Normal;
    }

    /// <summary>
    /// 启用 Vim 模式 — 激活 Vim 引擎并切换编辑模式,输出按键提示
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>表示异步操作完成的任务</returns>
    protected override async Task OnEnabledAsync(ChatCommandContext context) {
        var vimEngine = GetOptionalService<IVimEngine>(context);
        var editorModeService = GetOptionalService<IEditorModeService>(context);

        vimEngine?.Enable();
        editorModeService?.SetMode(EditorMode.Vim);
        TerminalHelper.WriteLine("Vim 模式: 已启用");
        TerminalHelper.WriteLine("使用 hjkl 移动，i 进入插入模式，Esc 返回普通模式");

        await PersistEditorModeAsync(context, EditorMode.Vim).ConfigureAwait(false);
    }

    /// <summary>
    /// 禁用 Vim 模式 — 停用 Vim 引擎并恢复标准编辑模式
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>表示异步操作完成的任务</returns>
    protected override async Task OnDisabledAsync(ChatCommandContext context) {
        var vimEngine = GetOptionalService<IVimEngine>(context);
        var editorModeService = GetOptionalService<IEditorModeService>(context);

        vimEngine?.Disable();
        editorModeService?.SetMode(EditorMode.Normal);
        TerminalHelper.WriteLine("Vim 模式: 已禁用");

        await PersistEditorModeAsync(context, EditorMode.Normal).ConfigureAwait(false);
    }

    /// <summary>
    /// 切换 Vim 模式 — 根据当前编辑模式在 Vim 与 Normal 之间互斥切换
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>表示异步操作完成的任务</returns>
    protected override async Task OnToggleAsync(ChatCommandContext context) {
        var vimEngine = GetOptionalService<IVimEngine>(context);
        var editorModeService = GetOptionalService<IEditorModeService>(context);

        var currentMode = await GetCurrentModeAsync(context).ConfigureAwait(false);
        var newMode = currentMode == EditorMode.Vim ? EditorMode.Normal : EditorMode.Vim;

        if (newMode == EditorMode.Vim) {
            vimEngine?.Enable();
            editorModeService?.SetMode(EditorMode.Vim);
            TerminalHelper.WriteLine("编辑模式: Vim");
            TerminalHelper.WriteLine("使用 hjkl 移动，i 进入插入模式，Esc 返回普通模式");
        } else {
            vimEngine?.Disable();
            editorModeService?.SetMode(EditorMode.Normal);
            TerminalHelper.WriteLine("编辑模式: Normal (标准 readline 键绑定)");
        }

        await PersistEditorModeAsync(context, newMode).ConfigureAwait(false);
    }

    /// <summary>持久化 editorMode —— 启动时 native TUI 读该键，只改内存会导致重启丢失。</summary>
    private static async Task PersistEditorModeAsync(ChatCommandContext context, EditorMode mode) {
        var configService = GetOptionalService<IConfigurationService>(context, typeof(IConfigurationService));
        if (configService is null) return;

        var value = mode == EditorMode.Vim ? "vim" : "default";
        if (await configService.SetAsync(ConfigKeys.EditorMode, value, context.CancellationToken).ConfigureAwait(false)) {
            return;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 打印当前状态 — Vim 命令不输出额外状态信息,直接返回已完成任务
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>表示异步操作完成的任务</returns>
    protected override Task PrintStatusAsync(ChatCommandContext context) => Task.CompletedTask;
}