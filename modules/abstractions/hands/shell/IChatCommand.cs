namespace JoinCode.ChatCommands;

/// <summary>
/// 聊天命令上下文
/// </summary>
public sealed class ChatCommandContext {
    /// <summary>
    /// 命令参数
    /// </summary>
    public required string Arguments { get; init; }

    /// <summary>
    /// 取消令牌
    /// </summary>
    public required CancellationToken CancellationToken { get; init; }

    /// <summary>
    /// 会话开始时间
    /// </summary>
    public DateTime SessionStartedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 会话ID
    /// </summary>
    public SessionId SessionId { get; init; } = SessionId.Empty;

    /// <summary>
    /// 清屏回调（可选，由REPL循环注入）
    /// </summary>
    public Action? ClearScreen { get; init; }

    /// <summary>
    /// 用户确认回调（可选，用于 /commit 等需要确认的命令）
    /// </summary>
    public Func<string, bool>? Confirm { get; init; }

    /// <summary>
    /// 用户输入回调（可选，用于 /commit 等需要输入的命令）
    /// </summary>
    public Func<string, string?>? Prompt { get; init; }

    /// <summary>
    /// 密码输入回调（可选，用于 /login 等需要安全输入的命令）
    /// </summary>
    public Func<string, string?>? ReadPassword { get; init; }

    /// <summary>
    /// TUI 会话选择器回调（可选，TUI 宿主注入）— 传入会话列表，返回用户选中的会话 ID 或 null（取消）。
    /// 命令侧 await 此回调等待用户选择；TUI 宿主挂载 SessionPickerDialog（IScrollItem）到滚动区，
    /// 用户 Enter/Esc 后 TaskCompletionSource 完成返回。非 TUI 宿主不注入，命令侧回退到 CLI 简化版 Selector。
    /// </summary>
    public Func<SessionPickerRequest, CancellationToken, Task<string?>>? BeginSessionPicker { get; init; }

    /// <summary>
    /// DI 服务容器 — composition 层通过 GetCommandServices() 扩展方法获取强类型 CommandServices
    /// </summary>
    public required IServiceProvider Services { get; init; }
}

/// <summary>
/// 聊天命令执行结果
/// </summary>
public sealed class ChatCommandResult {
    /// <summary>
    /// 是否继续聊天循环
    /// </summary>
    public bool ShouldContinue { get; init; } = true;

    /// <summary>
    /// 是否成功处理命令
    /// </summary>
    public bool IsHandled { get; init; } = true;

    /// <summary>
    /// 命令结果数据载荷（TASK070 C6/DSG046 — 命令层向宿主投影层回传结构化数据，
    /// 如 CompactCommand 携带 CompactSummaryData（composition 层 DTO）；
    /// CLI 直连路径忽略此字段（输出已由命令自渲染），宿主投影层据此发结构化事件）
    /// </summary>
    public object? Data { get; init; }

    /// <summary>
    /// 创建继续执行的结果
    /// </summary>
    public static ChatCommandResult Continue() => new() { ShouldContinue = true, IsHandled = true };

    /// <summary>
    /// 创建继续执行并携带数据载荷的结果（TASK070 C6 — 数据随结果透传给宿主投影层）
    /// </summary>
    public static ChatCommandResult ContinueWith(object data) => new() { ShouldContinue = true, IsHandled = true, Data = data };

    /// <summary>
    /// 创建退出聊天的结果
    /// </summary>
    public static ChatCommandResult Exit() => new() { ShouldContinue = false, IsHandled = true };

    /// <summary>
    /// 创建未处理的结果（命令不存在）
    /// </summary>
    public static ChatCommandResult NotHandled() => new() { ShouldContinue = true, IsHandled = false };
}

/// <summary>
/// 聊天命令接口
/// </summary>
public interface IChatCommand {
    /// <summary>获取命令名称。</summary>
    string Name { get; }

    /// <summary>获取命令描述。</summary>
    string Description { get; }

    /// <summary>获取用法说明。</summary>
    string Usage { get; }

    /// <summary>获取命令别名。</summary>
    string[] Aliases { get; }

    /// <summary>获取参数提示。</summary>
    string ArgumentHint { get; }

    /// <summary>获取是否隐藏。</summary>
    bool IsHidden { get; }

    /// <summary>
    /// 命令是否当前可用 — 对齐 TS CommandBase.isEnabled()
    /// 返回 false 时命令不可见且不可执行，用于动态门控（如 entitlement 检查）
    /// 默认 true（始终可用）
    /// </summary>
    bool IsEnabled => true;

    /// <summary>异步执行命令。</summary>
    Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context);
}