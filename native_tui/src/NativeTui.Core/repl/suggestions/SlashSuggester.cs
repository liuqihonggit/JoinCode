namespace NativeTui.Core.Repl;

/// <summary>
/// 斜杠命令补全状态机 — 对齐基准 commandSuggestions.ts + useTypeahead.tsx 的命令建议分支：
/// 触发（/ 开头、无空格、非 Esc 抑制态）；空查询全量可见命令（默认字母序，可选注入
/// CommandGrouping 走分组视图：recently-used top5 → builtin → user → project → policy）；
/// 二级排序（精确名 &gt; 精确切名 &gt; 前缀名短优先 &gt; 前缀切名 &gt; 子序列名 &gt; 子序列切名）；
/// 隐藏命令输入全名时前插；Dismiss 抑制同一输入，输入变化解除；
/// 选中索引循环导航（对齐基准 autocomplete previous/next 回绕）。
/// 两套排序并存：有查询走既有匹配排序，空查询在注入分组投影时走分组（未注入维持字母序零破坏）。
/// </summary>
public sealed class SlashSuggester
{
    private readonly IReadOnlyList<CommandSuggestion> _commands;
    private readonly CommandGrouping? _grouping;
    private readonly bool _argumentCompletion;
    private readonly bool _argumentEnterTyped;
    private string _currentInput = string.Empty;
    private string _suppressedInput = string.Empty;
    private bool _hasRealArgumentValues;

    /// <summary>当前建议列表（已过滤排序）。</summary>
    public IReadOnlyList<CommandSuggestion> Items { get; private set; } = [];

    /// <summary>选中索引（默认 0 = 首项预选，基准 commandItems 首项预选语义）。</summary>
    public int SelectedIndex { get; private set; }

    /// <summary>激活态（有建议项）。</summary>
    public bool IsActive => Items.Count > 0;

    /// <summary>选中项（无建议时 null）。</summary>
    public CommandSuggestion? Selected => Items.Count > 0 ? Items[SelectedIndex] : null;

    /// <summary>参数补全模式（"/cmd 参数前缀" 态 — 建议项为参数值或提示，渲染不带 / 前缀）。</summary>
    public bool IsArgumentMode { get; private set; }

    /// <summary>参数模式建议是真实值清单（可 Tab 补全/Enter 填入）— false 表示仅 ArgumentHint 占位提示
    ///（如 "&lt;question&gt;" — Tab/Enter 不得当参数值填入，修复：占位符被补全提交致 `/btw &lt;question&gt;` 字面量发给 AI）。</summary>
    public bool HasRealArgumentValues => _hasRealArgumentValues;

    /// <summary>本次输入期间用户是否用方向键移动过选中行（TASK407 — 未移动时 Enter 按输入原文执行，移动后才接受选中行）。</summary>
    public bool SelectionMoved { get; private set; }

    /// <summary>参数模式 Enter 是否提交输入原文（TASK407 子开关 — 仅方向键选中行后 Enter 接受该行）。</summary>
    public bool ArgumentEnterTypedEnabled => _argumentEnterTyped;

    /// <summary>幽灵文本后缀（基准 ghost text — 输入中途 " /前缀" token 的命令补全剩余部分，如 "act"；
    /// 激活时下拉互斥为空；空串 = 未激活）。</summary>
    public string GhostSuffix { get; private set; } = string.Empty;

    /// <summary>命令列宽 — 全量命令最长名 + 6（含 / 与列间距，基准预计算防过滤时布局跳动）。</summary>
    public int NameColumnWidth { get; }

    /// <summary>创建补全状态机 — commands 为宿主注入的全量命令清单；grouping 为空查询分组投影
    ///（可选注入 — null 维持既有字母序零破坏；注入后 "/" 空查询走分组视图，有查询仍走匹配排序）。
    /// argumentCompletion = TASK407 斜杠参数补全总开关（别名解析 + 多 token/二级参数值域）；
    /// argumentEnterTyped = 参数模式 Enter 按输入原文执行子开关（仅方向键选中行后接受选中行）。</summary>
    public SlashSuggester(
        IReadOnlyList<CommandSuggestion> commands,
        CommandGrouping? grouping = null,
        bool argumentCompletion = false,
        bool argumentEnterTyped = false)
    {
        _commands = commands;
        _grouping = grouping;
        _argumentCompletion = argumentCompletion;
        _argumentEnterTyped = argumentCompletion && argumentEnterTyped;
        NameColumnWidth = commands.Count > 0 ? commands.Max(c => c.Name.Length) + 6 : 0;
    }

    /// <summary>命令名是否在注入清单中（精确名匹配 — S10 接线：提交斜杠命令时使用记账的已知命令判定，
    /// 未知命令名不记账防污染 recently-used 分组）。</summary>
    public bool IsKnownCommand(string name) => _commands.Any(c => c.Name == name);

    /// <summary>命令名或别名是否在注入清单中（大小写不敏感）— 未登录门判定用：拼错的命令名放行给引擎，
    /// 由引擎回「未知命令 + 拼写建议」，不要用「命令未执行：未登录」掩盖真正的拼写错误。</summary>
    public bool IsKnownCommandOrAlias(string name) => _commands.Any(command =>
        command.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
        || command.Aliases.Any(alias => alias.Equals(name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>命令名或别名是否声明为无需登录即可执行。</summary>
    public bool IsAvailableWithoutLogin(string name) => _commands.Any(command =>
        command.IsAvailableWithoutLogin
        && (command.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || command.Aliases.Any(alias => alias.Equals(name, StringComparison.OrdinalIgnoreCase))));

    /// <summary>输入变化时刷新建议（用户按键编辑路径调用；程序化填充如历史导航不调用）。</summary>
    public void Update(string input)
    {
        _currentInput = input;
        SelectionMoved = false;
        if (input == _suppressedInput)
        {
            (Items, SelectedIndex, IsArgumentMode, GhostSuffix) = ([], 0, false, string.Empty);
            _hasRealArgumentValues = false;
            return;
        }

        _suppressedInput = string.Empty;
        var items = Match(input);
        GhostSuffix = items.Count == 0 && input.Length > 0 && input[0] != '/' ? MatchGhostSuffix(input) : string.Empty;
        (Items, SelectedIndex, IsArgumentMode) = (items, 0, IsArgumentInput(input));
        _hasRealArgumentValues = IsArgumentMode && HasRealArgumentValueInput(input);
    }

    /// <summary>Esc 关闭建议并抑制同一输入（基准 autocomplete:dismiss — dismissedForInputRef，ghost 与下拉共用抑制）。</summary>
    public void Dismiss()
    {
        _suppressedInput = _currentInput;
        SelectionMoved = false;
        _hasRealArgumentValues = false;
        (Items, SelectedIndex, IsArgumentMode, GhostSuffix) = ([], 0, false, string.Empty);
    }

    /// <summary>选中索引循环移动（正 = 向下，负 = 向上；越界回绕，基准循环语义）。</summary>
    public void Move(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }

        SelectedIndex = ((SelectedIndex + delta) % Items.Count + Items.Count) % Items.Count;
        SelectionMoved = true;
    }

    /// <summary>幽灵后缀计算（基准 getBestCommandMatch）— 取最后一个空白后 "/" 起始的尾部 token 查询，
    /// 找第一个前缀匹配命令名的剩余部分；无 token/空前缀/无匹配返回空串。</summary>
    private string MatchGhostSuffix(string input)
    {
        var queryStart = -1;
        for (var i = input.Length - 1; i >= 0; i--)
        {
            var ch = input[i];
            if (ch == '/' && (i == 0 || char.IsWhiteSpace(input[i - 1])))
            {
                queryStart = i + 1;
                break;
            }

            if (char.IsWhiteSpace(ch))
            {
                break;
            }
        }

        if (queryStart <= 0 || queryStart >= input.Length)
        {
            return string.Empty;
        }

        var query = input[queryStart..];
        var command = _commands.FirstOrDefault(c =>
            !c.IsHidden && c.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) && c.Name.Length > query.Length);
        return command is null ? string.Empty : command.Name[query.Length..];
    }

    /// <summary>匹配与排序 — 命令模式（"/前缀"）或参数模式（"/cmd 参数前缀"）；
    /// 不触发（非 / 开头/第二空格/未知命令/无参数元数据）时为空。</summary>
    private List<CommandSuggestion> Match(string input)
    {
        if (input.Length == 0 || input[0] != '/')
        {
            return [];
        }

        var firstSpace = input.IndexOf(' ');
        return firstSpace < 0 ? MatchCommand(input[1..]) : MatchArgument(input, firstSpace);
    }

    /// <summary>参数模式输入判定（供 IsArgumentMode 同步）。</summary>
    private bool IsArgumentInput(string input)
    {
        var firstSpace = input.IndexOf(' ');
        return firstSpace >= 0 && MatchArgument(input, firstSpace).Count > 0;
    }

    /// <summary>命令名模式匹配（无空格 — 二级排序链；空查询注入分组投影时走分组视图）。</summary>
    private List<CommandSuggestion> MatchCommand(string query)
    {
        if (query.Length == 0)
        {
            var visible = _commands.Where(c => !c.IsHidden).ToList();
            return _grouping is not null
                ? _grouping.Project(visible).ToList()
                : visible.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        }

        var ranked = _commands.Where(c => !c.IsHidden)
            .Select(c => (Command: c, Tier: MatchTier(c, query)))
            .Where(pair => pair.Tier >= 0)
            .OrderBy(pair => pair.Tier)
            .ThenBy(pair => pair.Command.Name.Length)
            .ThenBy(pair => pair.Command.Name, StringComparer.Ordinal)
            .Select(pair => pair.Command)
            .ToList();

        var hiddenExact = _commands.Where(c => c.IsHidden && MatchesExactly(c, query)).ToList();
        foreach (var hidden in hiddenExact)
        {
            ranked.Insert(0, hidden);
        }

        return ranked;
    }

    /// <summary>参数模式匹配 — "/cmd 参数前缀"：旧路径仅单 token（第二空格不触发）；
    /// TASK407 总开关开启后支持别名解析与多 token 二级值域（NestedArguments 按前置 token 序列取候选）。</summary>
    private List<CommandSuggestion> MatchArgument(string input, int firstSpace)
    {
        var commandName = input[1..firstSpace];
        var argumentPrefix = input[(firstSpace + 1)..];
        var command = FindArgumentCommand(commandName);
        if (command is null)
        {
            return [];
        }

        if (!_argumentCompletion)
        {
            return argumentPrefix.Contains(' ')
                ? []
                : MatchSingleArgument(command, argumentPrefix);
        }

        return MatchContextualArgument(command, argumentPrefix);
    }

    /// <summary>查找参数模式命令（名称或别名，大小写不敏感 — 总开关关闭时仅名称，保持旧行为）。</summary>
    private CommandSuggestion? FindArgumentCommand(string commandName) =>
        _commands.FirstOrDefault(c => c.Name.Equals(commandName, StringComparison.OrdinalIgnoreCase)
            || (_argumentCompletion && c.Aliases.Any(a => a.Equals(commandName, StringComparison.OrdinalIgnoreCase))));

    /// <summary>单 token 参数匹配（静态值域前缀过滤；无值域但有 ArgumentHint 时单条占位提示）。</summary>
    private static List<CommandSuggestion> MatchSingleArgument(CommandSuggestion command, string prefix)
    {
        if (command.ArgumentValues.Length > 0)
        {
            return FilterArgumentValues(command.ArgumentValues, prefix);
        }

        return command.ArgumentHint.Length > 0
            ? [new CommandSuggestion(command.ArgumentHint, command.Description, [], IsHidden: false, Kind: SuggestKind.Argument)]
            : [];
    }

    /// <summary>TASK407 多 token 参数匹配 — 当前 token 为第一个时走静态值域/占位提示；
    /// 已有前置 token 时按规范化后的前置序列查 NestedArguments 值域（如 /mcp remove → 服务器名）；
    /// 当前 token 以 - 开头时走选项名/选项值域分支（如 /mcp add &lt;name&gt; -t stdio）。</summary>
    private static List<CommandSuggestion> MatchContextualArgument(CommandSuggestion command, string argumentPrefix)
    {
        var lastSpace = argumentPrefix.LastIndexOf(' ');
        if (lastSpace < 0)
        {
            return MatchSingleArgument(command, argumentPrefix);
        }

        var preceding = NormalizeTokens(argumentPrefix[..lastSpace]);
        var currentPrefix = argumentPrefix[(lastSpace + 1)..];

        // 前置 token 是已知选项时，当前 token 是该选项的取值（如 `-t stdio` 的 stdio 前缀，不再要求以 - 开头）
        var lastPrecedingToken = preceding.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (lastPrecedingToken is not null
            && command.FlagValueFor(lastPrecedingToken) is { Length: > 0 } flagDomain)
        {
            return FilterArgumentValues(flagDomain, currentPrefix);
        }

        if (currentPrefix.Length > 0 && currentPrefix[0] == '-')
        {
            return MatchFlagArgument(command, preceding, currentPrefix);
        }

        var nested = preceding.Length > 0 ? command.NestedArgumentsFor(preceding) : null;
        return nested is { Length: > 0 }
            ? FilterArgumentValues(nested, currentPrefix)
            : [];
    }

    /// <summary>选项 token 补全 — 前置 token 是已知选项时补该选项值域（如 -t 后补传输类型）；
    /// 否则补选项名清单（短/长形式）；命令未声明选项值域时为空。</summary>
    private static List<CommandSuggestion> MatchFlagArgument(CommandSuggestion command, string preceding, string currentPrefix)
    {
        var lastPrecedingToken = preceding.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (lastPrecedingToken is not null
            && command.FlagValueFor(lastPrecedingToken) is { Length: > 0 } domain)
        {
            return FilterArgumentValues(domain, currentPrefix);
        }

        return command.FlagArguments is { Length: > 0 } flags
            ? FilterArgumentValues(flags, currentPrefix)
            : [];
    }

    /// <summary>参数值项前缀过滤（大小写不敏感；参数值项不带描述，避免重复命令描述噪声）。</summary>
    private static List<CommandSuggestion> FilterArgumentValues(string[] values, string prefix) =>
        values
            .Where(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(a => new CommandSuggestion(a, string.Empty, [], IsHidden: false, Kind: SuggestKind.Argument))
            .ToList();

    /// <summary>前置 token 规范化（压缩空白 — 连续空格不破坏 NestedArguments 键匹配）。</summary>
    private static string NormalizeTokens(string tokens) =>
        string.Join(' ', tokens.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>当前参数建议是否来自真实值域（静态值域或多 token 嵌套值域；占位提示为 false）。</summary>
    private bool HasRealArgumentValueInput(string input)
    {
        var firstSpace = input.IndexOf(' ');
        if (firstSpace < 0)
        {
            return false;
        }

        var command = FindArgumentCommand(input[1..firstSpace]);
        if (command is null)
        {
            return false;
        }

        var argumentPrefix = input[(firstSpace + 1)..];
        if (!_argumentCompletion)
        {
            return command.ArgumentValues.Length > 0;
        }

        var lastSpace = argumentPrefix.LastIndexOf(' ');
        if (lastSpace < 0)
        {
            return command.ArgumentValues.Length > 0;
        }

        var preceding = NormalizeTokens(argumentPrefix[..lastSpace]);
        var currentPrefix = argumentPrefix[(lastSpace + 1)..];
        var lastPrecedingToken = preceding.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (lastPrecedingToken is not null && command.FlagValueFor(lastPrecedingToken) is { Length: > 0 })
        {
            return true;
        }

        if (currentPrefix.Length > 0 && currentPrefix[0] == '-')
        {
            return command.FlagArguments is { Length: > 0 };
        }

        return preceding.Length > 0 && command.NestedArgumentsFor(preceding) is { Length: > 0 };
    }

    /// <summary>精确匹配（名或切名等于查询 — 名/别名统一 OrdinalIgnoreCase，F8 大小写不敏感对齐基准命令补全）。</summary>
    private static bool MatchesExactly(CommandSuggestion command, string query) =>
        command.Name.Equals(query, StringComparison.OrdinalIgnoreCase)
        || command.Aliases.Contains(query, StringComparer.OrdinalIgnoreCase);

    /// <summary>匹配层级 — -1 = 不匹配；0 = 精确名；1 = 精确切名；2 = 前缀名；3 = 前缀切名；4 = 子序列名；5 = 子序列切名。
    /// 名匹配统一 OrdinalIgnoreCase（F8 — /EXIT 精确匹配 exit 命令名，对齐基准命令补全大小写不敏感）。</summary>
    private static int MatchTier(CommandSuggestion command, string query)
    {
        if (command.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (command.Aliases.Contains(query, StringComparer.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (command.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (command.Aliases.Any(a => a.StartsWith(query, StringComparison.OrdinalIgnoreCase)))
        {
            return 3;
        }

        if (IsSubsequence(query, command.Name))
        {
            return 4;
        }

        // 别名字序列只在 3 字符起启用：1~2 字符几乎命中所有别名（真机 `/he` 由别名命中 /tasks(bashes)、
        // /rewind(checkpoint)，把 /help 淹在无关项里），命令名子序列保留（/share、/theme 仍属有价值近邻）。
        if (query.Length >= AliasSubsequenceMinQueryLength && command.Aliases.Any(a => IsSubsequence(query, a)))
        {
            return 5;
        }

        return -1;
    }

    /// <summary>子序列匹配（Fuse 简化）：query 各字符按顺序出现于 target（大小写不敏感）。</summary>
    private static bool IsSubsequence(string query, string target)
    {
        var matched = 0;
        foreach (var ch in target)
        {
            if (matched < query.Length && char.ToLowerInvariant(ch) == char.ToLowerInvariant(query[matched]))
            {
                matched++;
            }
        }

        return matched == query.Length;
    }

    /// <summary>
    /// 别名字序列匹配的最短查询长度 — 1~2 字符的别名字序列几乎命中所有命令
    /// （TASK214 真机：输入 `/he` 由别名带出 /tasks（bashes）、/rewind（checkpoint）等无关项）。
    /// 命令名子序列不受此限（名字本身是强相关信号）。
    /// </summary>
    private static readonly int AliasSubsequenceMinQueryLength = TuiParams.GetInt("SlashSuggester.AliasSubsequenceMinQueryLength"); // yaml默认 3
}
