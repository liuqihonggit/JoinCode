
namespace JoinCode.ChatCommands;

/// <summary>
/// 聊天命令注册表 — 管理斜杠命令的注册、查询、解析与分类，支持别名、缓存与遗留命令适配
/// </summary>
public sealed partial class ChatCommandRegistry : JoinCode.Abstractions.Interfaces.ICommandRegistry, ISlashCommandRegistry {
    private readonly CategorizedRegistry<string, IChatCommand, ChatCommandCategory> _registry;
    private readonly ILogger<ChatCommandRegistry>? _logger;
    private IReadOnlyList<ChatCommandInfo> _cachedCommandInfos = [];
    private bool _cachedCommandInfosValid;

    /// <summary>
    /// 构造 — 创建空注册表，命令名按 OrdinalIgnoreCase 比较
    /// </summary>
    /// <param name="logger">可选日志记录器</param>
    public ChatCommandRegistry(ILogger<ChatCommandRegistry>? logger = null) {
        _registry = new CategorizedRegistry<string, IChatCommand, ChatCommandCategory>(
            defaultCategory: ChatCommandCategory.Other,
            isEnabled: cmd => cmd.IsEnabled,
            comparer: StringComparer.OrdinalIgnoreCase);
        _logger = logger;
    }

    /// <summary>
    /// 注册命令 — 同名命令将被覆盖并记录警告，同时注册所有别名
    /// </summary>
    /// <param name="command">要注册的命令</param>
    public void Register(IChatCommand command) {
        if (_registry.ContainsKey(command.Name)) {
            _logger?.LogWarning("[ChatCommandRegistry] 命令 '{CommandName}' 已存在，将被覆盖", command.Name);
        }

        _registry.Register(command.Name, command, isCanonical: true);

        foreach (var alias in command.Aliases)
            _registry.RegisterAlias(alias, command);

        _cachedCommandInfosValid = false;
        _logger?.LogDebug("[ChatCommandRegistry] 已注册命令: {CommandName}", command.Name);
    }

    /// <summary>
    /// 注册命令分类 — 由源码生成器自动调用，特性解耦无需中央映射表
    /// </summary>
    public void SetCategory(string commandName, ChatCommandCategory category) => _registry.SetCategory(commandName, category);

    void JoinCode.Abstractions.Interfaces.ICommandRegistry.Register(JoinCode.Abstractions.Interfaces.ICommand command) {
        var adapter = new LegacyCommandAdapter(command);
        Register(adapter);
    }

    bool JoinCode.Abstractions.Interfaces.ICommandRegistry.UnregisterCommand(string commandName) {
        var removed = _registry.Unregister(commandName);
        if (removed) _cachedCommandInfosValid = false;
        return removed;
    }

    /// <summary>
    /// 批量注册命令
    /// </summary>
    /// <param name="commands">命令序列</param>
    public void RegisterRange(IEnumerable<IChatCommand> commands) {
        foreach (var command in commands)
            Register(command);
    }

    /// <summary>
    /// 按名称获取命令 — 未找到返回 null
    /// </summary>
    /// <param name="commandName">命令名称或别名</param>
    /// <returns>命令实例，未找到返回 null</returns>
    public IChatCommand? GetCommand(string commandName) {
        _registry.TryGetValue(commandName, out var cmd);
        return cmd;
    }

    /// <summary>
    /// 是否包含指定命令
    /// </summary>
    /// <param name="commandName">命令名称或别名</param>
    /// <returns>包含返回 true</returns>
    public bool HasCommand(string commandName) => _registry.ContainsKey(commandName);

    /// <summary>
    /// 获取所有规范化命令（不含别名）的只读字典
    /// </summary>
    /// <returns>命令名到命令实例的只读字典</returns>
    public IReadOnlyDictionary<string, IChatCommand> GetAllCommands() => _registry.GetAllCanonical();

    /// <summary>
    /// 按分类获取所有已启用的命令
    /// </summary>
    /// <param name="category">命令分类</param>
    /// <returns>该分类下所有已启用的命令列表</returns>
    public IReadOnlyList<IChatCommand> GetByCategory(ChatCommandCategory category) => _registry.GetByCategory(category);

    /// <summary>
    /// 解析用户输入 — 去除前导 / 后拆分命令名与参数
    /// </summary>
    /// <param name="input">原始用户输入</param>
    /// <returns>解析结果，包含命令名与参数</returns>
    public ChatCommandParseResult Parse(string input) {
        if (string.IsNullOrWhiteSpace(input)) {
            return ChatCommandParseResult.Failed("输入为空");
        }

        // 管道输入（echo "/help" | jcc）带尾随换行；不裁剪会让命令名含 \r\n 解析失败
        var trimmed = input.Trim().TrimStart('/').Trim();
        if (trimmed.Length == 0) {
            return ChatCommandParseResult.Failed("命令名称为空");
        }

        var spaceIndex = trimmed.IndexOf(' ');
        string commandName;
        string arguments;

        if (spaceIndex == -1) {
            commandName = trimmed;
            arguments = string.Empty;
        } else {
            commandName = trimmed[..spaceIndex];
            arguments = trimmed[(spaceIndex + 1)..].Trim();
        }

        return ChatCommandParseResult.Success(commandName, arguments);
    }

    /// <summary>
    /// 查找最接近的命令名（含别名，大小写不敏感）— 供未知命令提示给出拼写建议
    /// </summary>
    /// <param name="commandName">用户输入的命令名（可带前导 / 与空白）</param>
    /// <param name="suggestion">最近的命令名或别名；无足够接近的候选时为 null</param>
    /// <returns>找到足够接近的候选返回 true</returns>
    public bool TrySuggestClosestCommandName(string commandName, [NotNullWhen(true)] out string? suggestion) {
        suggestion = null;
        var target = commandName.Trim().TrimStart('/').Trim();
        if (target.Length == 0) return false;

        string? best = null;
        var bestDistance = int.MaxValue;
        foreach (var command in GetAllCommands().Values) {
            foreach (var candidate in command.Aliases.Prepend(command.Name)) {
                if (candidate.Length == 0 || string.Equals(candidate, target, StringComparison.OrdinalIgnoreCase))
                    continue;
                var distance = LevenshteinDistance(target, candidate);
                // 前缀命中（如 /his → /history）视为近邻，避免短输入因距离过大漏建议
                if (candidate.StartsWith(target, StringComparison.OrdinalIgnoreCase))
                    distance = 1;
                if (distance < bestDistance) {
                    bestDistance = distance;
                    best = candidate;
                }
            }
        }

        var threshold = target.Length <= 3 ? 1 : 2;
        if (best is null || bestDistance > threshold) return false;
        suggestion = best;
        return true;
    }

    private static int LevenshteinDistance(string source, string target) {
        var previous = new int[target.Length + 1];
        var current = new int[target.Length + 1];
        for (var j = 0; j <= target.Length; j++)
            previous[j] = j;

        for (var i = 1; i <= source.Length; i++) {
            current[0] = i;
            for (var j = 1; j <= target.Length; j++) {
                var cost = char.ToLowerInvariant(source[i - 1]) == char.ToLowerInvariant(target[j - 1]) ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }

        return previous[target.Length];
    }

    /// <summary>
    /// 获取所有命令信息（带分类）— 结果缓存，注册变更时自动失效
    /// </summary>
    /// <returns>命令信息列表</returns>
    public IEnumerable<ChatCommandInfo> GetCommandInfos() {
        if (!_cachedCommandInfosValid) {
            _cachedCommandInfos = _registry.GetCategorizedEntries()
                .Select(e => {
                    var chatCommand = e.Value as ChatCommandBase;
                    return new ChatCommandInfo(
                        e.Value.Name,
                        e.Value.Description,
                        e.Value.Usage,
                        e.Value.Aliases,
                        e.Value.ArgumentHint,
                        e.Value.IsHidden || !e.IsEnabled,
                        e.Category) {
                        Arguments = chatCommand?.Arguments ?? [],
                        Examples = chatCommand?.Examples ?? [],
                    };
                })
                .ToArray();
            _cachedCommandInfosValid = true;
        }
        return _cachedCommandInfos;
    }
}

internal sealed class LegacyCommandAdapter : IChatCommand {
    private readonly JoinCode.Abstractions.Interfaces.ICommand _legacyCommand;

    /// <summary>获取命令名称。</summary>
    public string Name => _legacyCommand.Name;
    /// <summary>获取命令描述。</summary>
    public string Description => _legacyCommand.Description;
    /// <summary>获取命令用法。</summary>
    public string Usage => _legacyCommand.Usage;
    /// <summary>获取命令别名数组。</summary>
    public string[] Aliases => [];
    /// <summary>获取参数提示。</summary>
    public string ArgumentHint => string.Empty;
    /// <summary>获取命令是否隐藏。</summary>
    public bool IsHidden => false;
    /// <summary>获取命令是否启用。</summary>
    public bool IsEnabled => true;

    /// <summary>构造 LegacyCommandAdapter。</summary>
    /// <param name="legacyCommand">被适配的遗留命令实例。</param>
    public LegacyCommandAdapter(JoinCode.Abstractions.Interfaces.ICommand legacyCommand) {
        _legacyCommand = legacyCommand;
    }

    /// <summary>异步执行命令。</summary>
    /// <param name="context">聊天命令上下文。</param>
    public async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var legacyContext = new LegacyCommandContext(context, _legacyCommand.Name);
        await _legacyCommand.ExecuteAsync(legacyContext, context.CancellationToken).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }
}

internal sealed class LegacyCommandContext : JoinCode.Abstractions.Interfaces.ICommandContext {
    private readonly ChatCommandContext _context;
    private readonly string _commandName;

    /// <summary>构造 LegacyCommandContext。</summary>
    /// <param name="context">聊天命令上下文。</param>
    /// <param name="commandName">命令名称。</param>
    public LegacyCommandContext(ChatCommandContext context, string commandName) {
        _context = context;
        _commandName = commandName;
    }

    /// <summary>获取原始输入字符串。</summary>
    public string RawInput => "/" + _commandName + " " + _context.Arguments;
    /// <summary>获取命令名称。</summary>
    public string CommandName => _commandName;
    /// <summary>获取参数数组。</summary>
    public string[] Arguments => _context.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    /// <summary>获取会话标识。</summary>
    public SessionId SessionId => _context.SessionId;
    /// <summary>获取日志记录器。</summary>
    public ILogger Logger { get; } = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    /// <summary>获取控制台输出接口。</summary>
    public JoinCode.Abstractions.Interfaces.IConsoleOutput ConsoleOutput { get; } = new LegacyConsoleOutput();

    /// <summary>输出普通消息。</summary>
    /// <param name="message">消息内容。</param>
    public void Output(string message) => TerminalHelper.WriteLine(message);
    /// <summary>输出错误消息。</summary>
    /// <param name="message">消息内容。</param>
    public void OutputError(string message) => TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
    /// <summary>输出成功消息。</summary>
    /// <param name="message">消息内容。</param>
    public void OutputSuccess(string message) => TerminalHelper.WriteLine($"{TerminalColors.Success}{message}{AnsiStyleEnumConstants.Reset}");
    /// <summary>输出警告消息。</summary>
    /// <param name="message">消息内容。</param>
    public void OutputWarning(string message) => TerminalHelper.WriteLine($"{TerminalColors.Warning}{message}{AnsiStyleEnumConstants.Reset}");
    /// <summary>提示用户输入。</summary>
    /// <param name="message">提示信息。</param>
    public string? Prompt(string message) => _context.Prompt?.Invoke(message);
    /// <summary>请求用户确认。</summary>
    /// <param name="message">提示信息。</param>
    public bool Confirm(string message) => _context.Confirm?.Invoke(message) ?? false;
    /// <summary>输出指定颜色的消息。</summary>
    /// <param name="message">消息内容。</param>
    /// <param name="color">文本颜色。</param>
    public void Output(string message, ConsoleColor color) => TerminalHelper.WriteLine(message);
    /// <summary>读取密码输入。</summary>
    /// <param name="prompt">提示信息。</param>
    public string ReadPassword(string prompt) => _context.ReadPassword?.Invoke(prompt) ?? string.Empty;
}

internal sealed class LegacyConsoleOutput : JoinCode.Abstractions.Interfaces.IConsoleOutput {
    /// <summary>输出一行消息。</summary>
    /// <param name="message">消息内容。</param>
    public void WriteLine(string message) => TerminalHelper.WriteLine(message);
    /// <summary>输出错误消息。</summary>
    /// <param name="message">消息内容。</param>
    public void WriteError(string message) => TerminalHelper.WriteLine($"{TerminalColors.Error}{message}{AnsiStyleEnumConstants.Reset}");
    /// <summary>输出成功消息。</summary>
    /// <param name="message">消息内容。</param>
    public void WriteSuccess(string message) => TerminalHelper.WriteLine($"{TerminalColors.Success}{message}{AnsiStyleEnumConstants.Reset}");
    /// <summary>输出警告消息。</summary>
    /// <param name="message">消息内容。</param>
    public void WriteWarning(string message) => TerminalHelper.WriteLine($"{TerminalColors.Warning}{message}{AnsiStyleEnumConstants.Reset}");
    /// <summary>提示用户输入。</summary>
    /// <param name="message">提示信息。</param>
    /// <param name="input">用户输入；非交互模式或测试环境为 null。</param>
    /// <returns>true=读取到输入；false=非交互模式。</returns>
    public bool TryGetPrompt(string message, [NotNullWhen(true)] out string? input) {
        // 非交互模式或测试环境返回 false，避免无限等待
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            input = null;
            return false;
        }
        TerminalHelper.WriteRaw(message);
        input = TerminalHelper.ReadLine();
        return input is not null;
    }
    /// <summary>请求用户确认。</summary>
    /// <param name="message">提示信息。</param>
    public bool Confirm(string message) {
        // 非交互模式或测试环境默认拒绝
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            return false;
        } else {
            TerminalHelper.WriteRaw($"{message} (y/N) ");
            return TerminalHelper.ReadLine()?.ToLowerInvariant() == "y";
        }
    }
    /// <summary>输出指定颜色的一行消息。</summary>
    /// <param name="message">消息内容。</param>
    /// <param name="color">文本颜色。</param>
    public void WriteLine(string message, ConsoleColor color) => TerminalHelper.WriteLine(message);
    /// <summary>读取密码输入。</summary>
    /// <param name="prompt">提示信息。</param>
    public string ReadPassword(string prompt) {
        // 非交互模式或测试环境回退：返回空字符串
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            TerminalHelper.WriteLine(prompt);
            return string.Empty;
        }

        TerminalHelper.WriteRaw(prompt);
        var password = new System.Text.StringBuilder();
        while (true) {
            var key = TerminalHelper.ReadKey(true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) {
                if (password.Length > 0) password.Remove(password.Length - 1, 1);
            } else {
                password.Append(key.KeyChar);
            }
        }
        TerminalHelper.NewLine();
        return password.ToString();
    }
}

/// <summary>
/// 命令信息记录 — 包含命令元数据与分类，用于列表展示
/// </summary>
/// <param name="Name">命令名称</param>
/// <param name="Description">命令描述</param>
/// <param name="Usage">用法示例</param>
/// <param name="Aliases">命令别名数组</param>
/// <param name="ArgumentHint">参数提示文本</param>
/// <param name="IsHidden">是否隐藏</param>
/// <param name="Category">命令分类</param>
public sealed record ChatCommandInfo(string Name, string Description, string Usage, string[] Aliases, string ArgumentHint, bool IsHidden, ChatCommandCategory Category = ChatCommandCategory.Other) {
    /// <summary>结构化参数说明（来自 [ChatCommandArg]，供 /help &lt;命令&gt; 展示）。</summary>
    public IReadOnlyList<ChatCommandArgumentInfo> Arguments { get; init; } = [];

    /// <summary>典型用法示例（来自 [ChatCommand] Examples）。</summary>
    public IReadOnlyList<string> Examples { get; init; } = [];

    /// <summary>
    /// 简化构造 — 别名空、参数提示空、不隐藏、分类为 Other
    /// </summary>
    /// <param name="Name">命令名称</param>
    /// <param name="Description">命令描述</param>
    /// <param name="Usage">用法示例</param>
    public ChatCommandInfo(string Name, string Description, string Usage) : this(Name, Description, Usage, [], string.Empty, false, ChatCommandCategory.Other) { }
}

/// <summary>斜杠命令参数帮助条目 — 与 [ChatCommandArg] 特性一一对应。</summary>
/// <param name="Name">参数名。</param>
/// <param name="Type">参数类型（string/number/boolean/array/object）。</param>
/// <param name="Description">参数描述。</param>
/// <param name="Required">是否必填。</param>
/// <param name="Default">默认值文本。</param>
/// <param name="Enum">允许的枚举值。</param>
/// <param name="ItemsType">数组元素类型。</param>
/// <param name="ItemsDescription">数组元素描述。</param>
public sealed record ChatCommandArgumentInfo(
    string Name,
    string Type,
    string Description,
    bool Required,
    string? Default,
    string[] Enum,
    string? ItemsType,
    string? ItemsDescription);

/// <summary>
/// 命令解析结果 — 由 ChatCommandRegistry.Parse 产生，标记成功/失败及命令名、参数、错误信息
/// </summary>
public sealed partial class ChatCommandParseResult {
    /// <summary>是否解析成功</summary>
    public bool IsSuccess { get; private set; }
    /// <summary>命令名称（成功时有效）</summary>
    public string? CommandName { get; private set; }
    /// <summary>命令参数（成功时有效，已 Trim）</summary>
    public string Arguments { get; private set; } = string.Empty;
    /// <summary>错误信息（失败时有效）</summary>
    public string? ErrorMessage { get; private set; }

    private ChatCommandParseResult() { }

    /// <summary>
    /// 构造成功结果
    /// </summary>
    /// <param name="commandName">命令名称</param>
    /// <param name="arguments">命令参数</param>
    /// <returns>成功解析结果</returns>
    public static ChatCommandParseResult Success(string commandName, string arguments) => new() {
        IsSuccess = true,
        CommandName = commandName,
        Arguments = arguments
    };

    /// <summary>
    /// 构造失败结果
    /// </summary>
    /// <param name="errorMessage">错误信息</param>
    /// <returns>失败解析结果</returns>
    public static ChatCommandParseResult Failed(string errorMessage) => new() {
        IsSuccess = false,
        ErrorMessage = errorMessage
    };
}