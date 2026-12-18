namespace JoinCode.ChatCommands;

/// <summary>
/// 命令服务容器扩展 — 从 ChatCommandContext.Services (IServiceProvider) 获取强类型 CommandServices
/// </summary>
public static class ChatCommandContextExtensions {
    /// <summary>
    /// 从 DI 容器获取 CommandServices 强类型服务包
    /// </summary>
    public static CommandServices GetCommandServices(this ChatCommandContext context) {
        return context.Services.GetService<CommandServices>()
            ?? throw new InvalidOperationException("CommandServices 未注册到 DI 容器");
    }

    /// <summary>
    /// 尝试获取 CommandServices — 未注册时返回 null（用于 ?. 模式）
    /// </summary>
    public static CommandServices? TryGetCommandServices(this ChatCommandContext context) {
        return context.Services.GetService<CommandServices>();
    }
}

/// <summary>
/// 聊天命令抽象基类 — 从 ChatCommandAttribute 特性读取命令元数据（名称、描述、用法、别名等），
/// 子类只需 override ExecuteAsync 实现具体逻辑，可选 override 各属性实现动态门控
/// </summary>
public abstract class ChatCommandBase : IChatCommand {
    private readonly ChatCommandAttribute? _attr;
    private readonly Lazy<IReadOnlyList<ChatCommandArgumentInfo>> _argumentInfos;

    /// <summary>
    /// 构造 — 反射读取类型上的 ChatCommandAttribute 特性缓存到 _attr
    /// </summary>
    protected ChatCommandBase() {
        _attr = GetType().GetCustomAttributes(typeof(ChatCommandAttribute), false).Cast<ChatCommandAttribute>().FirstOrDefault();
        _argumentInfos = new Lazy<IReadOnlyList<ChatCommandArgumentInfo>>(LoadArgumentInfos);
    }

    private IReadOnlyList<ChatCommandArgumentInfo> LoadArgumentInfos() => GetType()
        .GetCustomAttributes(typeof(ChatCommandArgAttribute), false)
        .Cast<ChatCommandArgAttribute>()
        .Select(a => new ChatCommandArgumentInfo(
            a.Name,
            a.Type,
            a.Description,
            a.Required,
            a.Default,
            a.Enum ?? [],
            a.ItemsType,
            a.ItemsDescription))
        .ToArray();

    /// <summary>命令名称 — 从特性读取</summary>
    public virtual string Name => _attr?.Name ?? string.Empty;
    /// <summary>命令描述 — 从特性读取</summary>
    public virtual string Description => _attr?.Description ?? string.Empty;
    /// <summary>命令用法 — 从特性读取</summary>
    public virtual string Usage => _attr?.Usage ?? string.Empty;
    /// <summary>命令别名 — 从特性读取</summary>
    public virtual string[] Aliases => _attr?.Aliases ?? [];
    /// <summary>参数提示文本 — 从特性读取</summary>
    public virtual string ArgumentHint => _attr?.ArgumentHint ?? string.Empty;

    /// <summary>
    /// 结构化参数说明 — 从 <see cref="ChatCommandArgAttribute"/> 读取并缓存，供 /help &lt;命令&gt; 显示每个参数的含义/必填/枚举/默认值。
    /// 与源码生成器写入 MCP schema 的是同一份特性，避免帮助与 AI 调用口径漂移。
    /// </summary>
    public virtual IReadOnlyList<ChatCommandArgumentInfo> Arguments => _argumentInfos.Value;

    /// <summary>典型用法示例 — 从特性读取</summary>
    public virtual IReadOnlyList<string> Examples => _attr?.Examples ?? [];
    /// <summary>是否隐藏命令 — 从特性读取</summary>
    public virtual bool IsHidden => _attr?.IsHidden ?? false;

    /// <summary>
    /// 是否暴露给 MCP（AI 可调用）— 从特性读取
    /// </summary>
    public virtual bool ExposeToMcp => _attr?.ExposeToMcp ?? false;

    /// <summary>
    /// ToolKind — 从特性读取，决定注入策略
    /// </summary>
    public virtual ToolKind Kind => _attr?.Kind ?? ToolKind.Slash;

    /// <summary>
    /// 命令是否当前可用 — 对齐 TS CommandBase.isEnabled()
    /// 默认从特性读取，子类可 override 实现动态门控
    /// </summary>
    public virtual bool IsEnabled => _attr?.IsEnabled ?? true;

    /// <summary>
    /// 执行命令 — 子类实现具体逻辑
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public abstract Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context);

    /// <summary>
    /// 从 ServiceProvider 获取服务，未注册时输出错误并返回 null
    /// </summary>
    internal static T? GetService<T>(ChatCommandContext context) where T : class {
        var service = context.Services.GetService<T>();
        if (service is null && !TerminalHelper.IsInputRedirected) {
            var message = $"{typeof(T).Name} 服务未初始化";
            ChatCommandErrorTelemetry.RecordMessage("GetService", message);
            TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
        }
        return service;
    }

    /// <summary>
    /// 可选依赖 — 未注册即返回 null 且**不输出**。
    /// 用于缺失属于受支持路径的依赖（可选缓存、编辑器引擎、建议源等）：调用点本就用 <c>?.</c> 降级，
    /// 再打一行「IXxx 服务未初始化」只会把内部接口名泄漏到命令结果里（如 /clear 首行
    /// 「IFileSuggestionCache 服务未初始化」、/vim 首行「IVimEngine 服务未初始化」），用户无从处理。
    /// </summary>
    internal static T? GetOptionalService<T>(ChatCommandContext context) where T : class =>
        context.Services.GetService<T>();

    /// <summary>可选依赖（非泛型接口类型）— 同 <see cref="GetOptionalService{T}(ChatCommandContext)"/>，缺失即静默。</summary>
    internal static T? GetOptionalService<T>(ChatCommandContext context, Type serviceType) where T : class =>
        context.Services.GetService(serviceType) as T;

    /// <summary>
    /// 从 ServiceProvider 获取服务（非泛型版本），未注册时输出错误并返回 null
    /// </summary>
    internal static T? GetService<T>(ChatCommandContext context, Type serviceType) where T : class {
        var service = context.Services.GetService(serviceType) as T;
        if (service is null && !TerminalHelper.IsInputRedirected) {
            var message = $"{serviceType.Name} 服务未初始化";
            ChatCommandErrorTelemetry.RecordMessage("GetService", message);
            TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
        }
        return service;
    }

    /// <summary>ChatService 在模型没有返回内容时使用的占位文案。</summary>
    private const string EmptyResponseFallback = "抱歉，我无法生成回复。";

    /// <summary>
    /// 判断 ChatService 返回值是否为模型无内容时的通用兜底文案。
    /// 调用型命令不能把这句话当成真实结果直接展示（或写入会话摘要），应提示模型/网络不可用。
    /// </summary>
    internal static bool IsEmptyResponseFallback(string? text) =>
        string.IsNullOrWhiteSpace(text) || text.StartsWith(EmptyResponseFallback, StringComparison.Ordinal);

    /// <summary>
    /// 统一错误处理
    /// </summary>
    internal static void HandleError(string operation, Exception ex) {
        ChatCommandErrorTelemetry.RecordHandled(operation, ex);
        TerminalHelper.WriteLine($"{TerminalColors.Error}{operation}失败: {FormatUserError(ex)}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 用户可见错误文本 — 去掉异常消息开头由内部基础设施附加的阶段前缀
    /// （如 <c>[Hub.StreamingChatCompletion] HTTP 400: ...</c>），保留 <c>[BRN010]</c>/<c>[CMP123]</c>
    /// 等可行动业务码。用户报障时贴出的文案不应出现内部类型/阶段名。
    /// </summary>
    public static string FormatUserError(Exception ex) {
        ArgumentNullException.ThrowIfNull(ex);
        return SanitizeErrorDetail(ex.Message);
    }

    /// <summary>剥离开头的内部阶段标签（含点号且仅 ASCII 标识符字符），业务码不含点故原样保留。</summary>
    internal static string SanitizeErrorDetail(string? message) {
        if (string.IsNullOrWhiteSpace(message)) return message ?? string.Empty;

        var text = message.AsSpan().TrimStart();
        while (text.Length > 2 && text[0] == '[') {
            var close = text.IndexOf(']');
            if (close <= 1) break;
            if (!IsInternalStageTag(text.Slice(1, close - 1))) break;
            text = text.Slice(close + 1).TrimStart();
        }
        return text.ToString();
    }

    private static bool IsInternalStageTag(ReadOnlySpan<char> tag) {
        var hasDot = false;
        foreach (var ch in tag) {
            if (ch == '.') {
                hasDot = true;
                continue;
            }
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '_') return false;
        }
        return hasDot;
    }

    /// <summary>
    /// 获取标准化参数文本。
    /// <para><c>slash_call</c> 把 key=value / JSON 规范化成 JSON 对象串放进 <see cref="ChatCommandContext.Arguments"/>，
    /// 若直接 Trim 会把整串 <c>{"vendor":"openai"}</c> 当成参数值（如 /vendor 报「未知供应商」）。
    /// 这里对 JSON 对象复用 <see cref="GetSplitArgs"/> 抽值后拼回「还原后的原始文本」，与 TUI 手输形态一致；
    /// 非 JSON 仍走原来的 Trim，避免影响位置参数命令。多段命令据此可自行 Split，不必逐命令改。
    /// 整串参数为 shell 风格外层引号时统一剥离，避免 /effort "high"、/resume "id" 等命令各自漏处理。</para>
    /// </summary>
    internal static string GetNormalizedArgs(ChatCommandContext context) {
        var raw = context.Arguments.Trim();
        if (raw.StartsWith('{') && raw.EndsWith('}')) {
            var values = GetSplitArgs(context);
            if (values.Length > 0) return Unquote(string.Join(" ", values));
        }
        return Unquote(raw);
    }

    /// <summary>
    /// 无参命令统一拒绝多余参数 — 静默忽略会让 <c>/status foo</c> 看起来像带过滤条件生效。
    /// 返回 true 表示已经提示错误，调用方应立即结束命令。
    /// </summary>
    protected bool RejectUnexpectedArguments(ChatCommandContext context) {
        var args = GetNormalizedArgs(context);
        if (string.IsNullOrWhiteSpace(args)) return false;
        if (IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            return true;
        }

        var message = $"未知参数: {args}。用法: {Usage}（不接受参数）";
        ChatCommandErrorTelemetry.RecordMessage("RejectUnexpectedArguments", message);
        TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    /// <summary>是否显式求帮助（-h/--help）— 不能被当成业务参数/自由正文送给模型或落盘。</summary>
    internal static bool IsHelpFlag(string? args) =>
        args is not null && args.Trim() is JccCliArgEnumConstants.HelpAlias__h or JccCliArgEnumConstants.Help;

    /// <summary>
    /// 剥离整串外层成对引号 — 用户按 shell 习惯给带空格路径/命令加引号时，引号不应进入实际取值
    /// （<c>/add-dir "C:\my dir"</c> 的引号只是手输分隔符）。
    /// </summary>
    internal static string Unquote(string value) {
        if (value.Length < 2) return value;
        var quote = value[0];
        if (quote is not ('\'' or '"') || value[^1] != quote) return value;
        // 只有整串是一对闭合引号时才剥离：`"set" "openai"` 的首尾也是引号，
        // 直接去首尾会把两个独立参数拼成 `set" "openai`。
        return value.IndexOf(quote, 1, value.Length - 2) >= 0 ? value : value[1..^1];
    }

    /// <summary>
    /// 子命令词边界匹配 — 整串取参时按前缀分派会误命中：<c>/tag address</c> 命中 <c>add</c> 后
    /// 把 <c>ress</c> 当标签名、<c>/workflows runner</c> 命中 <c>run</c> 后把 <c>ner</c> 当工作流名，
    /// 结果是「静默操作了另一个名字」。这里要求子命令后必须是串尾或空白。
    /// </summary>
    /// <param name="args">整串参数（通常是 <see cref="GetNormalizedArgs"/> 的返回值）。</param>
    /// <param name="subCommand">子命令字面量。</param>
    /// <param name="rest">命中时返回子命令之后的剩余串（已 Trim）；未命中为空串。</param>
    /// <returns>命中返回 true。</returns>
    internal static bool TryTakeSubCommand(string args, string subCommand, out string rest) {
        rest = string.Empty;
        if (args.Length < subCommand.Length || !args.StartsWith(subCommand, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        if (args.Length > subCommand.Length && args[subCommand.Length] is not (' ' or '	')) {
            return false;
        }

        rest = args[subCommand.Length..].Trim();
        return true;
    }

    /// <summary>
    /// 获取拆分后的参数数组。
    /// <para><c>slash_call</c> 把 key=value / JSON 都规范化成 JSON 字符串放进 <see cref="ChatCommandContext.Arguments"/>，
    /// 只按空格 Split 会把 <c>{"flags":"-p"}</c> 当成一个整体参数，命令里的 ParseFlags 永远匹配不到。
    /// 这里对「以 { 开头的动态参数对象」提取各字段值（ADR 0133 允许 JsonDocument 做动态字段提取），
    /// 其他形态仍走原来的空格拆分，避免影响既有位置参数命令。</para>
    /// </summary>
    internal static string[] GetSplitArgs(ChatCommandContext context) {        var raw = context.Arguments.Trim();
        if (raw.StartsWith('{') && raw.EndsWith('}')) {
            try {
                using var doc = JsonDocument.Parse(raw);
                var values = new List<string>();
                string? rawArgsText = null;
                var fieldCount = 0;
                foreach (var property in doc.RootElement.EnumerateObject()) {
                    fieldCount++;
                    var value = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString()
                        : property.Value.ToString();
                    if (property.NameEquals("args") && property.Value.ValueKind == JsonValueKind.String) {
                        rawArgsText = value;
                    }
                    if (!string.IsNullOrEmpty(value)) values.Add(value);
                }
                // slash_call 的裸文本参数只有一个 args 字段；不给它拆词的话，
                // /tasks detail 9999 之类的多段命令会把整串当子命令，报「未知操作: detail 9999」
                if (values.Count == 1 && fieldCount == 1 && rawArgsText is not null) {
                    return rawArgsText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Unquote).ToArray();
                }
                if (values.Count > 0) return values.Select(Unquote).ToArray();
            } catch (JsonException ex) {
                // 非标准 JSON 交给原来的拆分路径，由命令自己报错并给出正确写法。
                Diag.WriteLine($"[SLASH-ARGS] 参数不是合法 JSON，回退空格拆分: {ex.Message}");
            }
        }
        return raw.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Unquote).ToArray();
    }
}