namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 编译命令识别（DSG059）— 把"这条 shell 命令最终会不会跑编译"从"首 token 是不是 dotnet"
/// 提升到"展开包装器与前缀后的真实命令"，并输出<b>归一化后的编译命令</b>给编译队列执行。
/// <para>
/// 动机（真机取证）：原先只看首 token，<c>pwsh -Command "dotnet build"</c>、<c>cd X; dotnet build</c>、
/// <c>$env:X=1; dotnet build</c>、<c>Build-AllDomains.ps1</c> 全部放行 —— 绕过编译队列与跨进程构建锁，
/// 两个全量编译并发时还会互相清 <c>artifacts/obj</c>，把对方依赖的引用程序集删掉（CS0006）。
/// </para>
/// <para>
/// 只做识别不做执行：归一化命令保证队列入队的是 <c>dotnet build …</c> 本体，而不是一层 pwsh 包装。
/// 拿不准一律判否：字符串内容（<c>Write-Output "dotnet build"</c> / <c>echo dotnet build</c>）不参与判定，
/// 宁可漏拦一次，也不要把普通命令塞进编译队列。
/// </para>
/// </summary>
public static class BuildCommandDetector {
    /// <summary>包装器递归展开深度上限 — 防构造深层嵌套把解析拖成 O(n^depth)。</summary>
    internal static readonly int MaxDepth = FeatureFlagCatalog.GetInt("BuildCommandDetector.MaxDepth"); // yaml默认 3

    /// <summary><c>dotnet</c> 下会真正跑编译的子命令 — restore/format/run 不在内。</summary>
    private static readonly HashSet<string> BuildVerbs = new(StringComparer.OrdinalIgnoreCase) {
        "build", "test", "publish", "msbuild",
    };

    /// <summary>会把真实命令放在参数里的包装器。</summary>
    private static readonly HashSet<string> Wrappers = new(StringComparer.OrdinalIgnoreCase) {
        "pwsh", "powershell", "bash", "sh", "cmd",
    };

    /// <summary>判断命令是否会在本机跑编译。</summary>
    /// <param name="command">shell 命令原文。</param>
    /// <returns>是编译命令时返回 <see langword="true"/>。</returns>
    public static bool IsBuildCommand(string? command) => TryMatch(command, out _);

    /// <summary>判断命令是否跑编译，并给出归一化后的编译命令。</summary>
    /// <param name="command">shell 命令原文。</param>
    /// <param name="coreCommand">归一化编译命令（剥掉包装器与变量前缀）；未匹配时为空串。</param>
    /// <returns>是编译命令时返回 <see langword="true"/>。</returns>
    public static bool TryMatch(string? command, out string coreCommand) {
        coreCommand = string.Empty;
        if (string.IsNullOrWhiteSpace(command))
            return false;
        return TryMatchCore(command, 0, out coreCommand);
    }

    private static bool TryMatchCore(string text, int depth, out string coreCommand) {
        coreCommand = string.Empty;
        if (depth > MaxDepth)
            return false;

        foreach (var segment in SplitSegments(text)) {
            if (TryMatchSegment(segment, depth, out coreCommand))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 按 <c>;</c> <c>&amp;&amp;</c> <c>||</c> <c>|</c> 换行切段 — 引号内与括号内不切。
    /// 单个 <c>&amp;</c> 是 PowerShell 的调用运算符（<c>&amp; 'dotnet.exe' build</c>），保留在段内。
    /// </summary>
    internal static List<string> SplitSegments(string text) {
        var segments = new List<string>();
        var builder = new StringBuilder();
        var quote = '\0';
        var parens = 0;

        for (var index = 0; index < text.Length; index++) {
            var ch = text[index];
            if (quote != '\0') {
                builder.Append(ch);
                if (ch == quote)
                    quote = '\0';
                continue;
            }

            if (ch is '\'' or '"') { quote = ch; builder.Append(ch); continue; }
            if (ch == '(') { parens++; builder.Append(ch); continue; }
            if (ch == ')') {
                if (parens > 0)
                    parens--;
                builder.Append(ch);
                continue;
            }
            if (TryConsumeSeparator(text, ref index, parens, builder, segments))
                continue;

            builder.Append(ch);
        }

        FlushSegment(builder, segments);
        return segments;
    }

    private static bool TryConsumeSeparator(
        string text, ref int index, int parens, StringBuilder builder, List<string> segments) {
        if (parens != 0)
            return false;

        switch (text[index]) {
            case ';' or '\n' or '\r':
                FlushSegment(builder, segments);
                return true;
            case '&':
                if (index + 1 < text.Length && text[index + 1] == '&') {
                    FlushSegment(builder, segments);
                    index++;
                    return true;
                }
                return false;
            case '|':
                FlushSegment(builder, segments);
                if (index + 1 < text.Length && text[index + 1] == '|')
                    index++;
                return true;
            default:
                return false;
        }
    }

    private static void FlushSegment(StringBuilder builder, List<string> segments) {
        var value = builder.ToString().Trim();
        if (value.Length > 0)
            segments.Add(value);
        builder.Clear();
    }

    private static bool TryMatchSegment(string segment, int depth, out string coreCommand) {
        coreCommand = string.Empty;

        var text = segment.Trim();
        while (text.StartsWith('&'))
            text = text[1..].TrimStart();
        if (text.Length > 2 && text[0] == '(' && text[^1] == ')')
            text = text[1..^1].Trim();
        if (text.Length == 0 || IsAssignmentPrefix(text))
            return false;

        var (first, rest) = TakeToken(text);
        if (first.Length == 0)
            return false;
        var executable = ExecutableName(first);

        if (executable.Equals("dotnet", StringComparison.OrdinalIgnoreCase)) {
            var (verb, _) = TakeToken(rest);
            if (!BuildVerbs.Contains(verb))
                return false;
            coreCommand = text;
            return true;
        }

        if (executable.Equals("msbuild", StringComparison.OrdinalIgnoreCase)) {
            coreCommand = text;
            return true;
        }

        if (Wrappers.Contains(executable)) {
            var inner = ExtractWrapperCommand(rest, executable);
            if (inner.Length == 0)
                return false;

            // pwsh <Build-*.ps1>：脚本本身就是编译入口，队列执行的应仍是这条脚本命令
            if (IsBuildScript(inner)) {
                coreCommand = text;
                return true;
            }

            return TryMatchCore(inner, depth + 1, out coreCommand);
        }

        // 直接执行脚本（./Build-AllDomains.ps1）
        if (first.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) && IsBuildScript(first)) {
            coreCommand = $"pwsh -NoProfile -File {text}";
            return true;
        }

        return false;
    }

    /// <summary>变量赋值/导出前缀不是可执行命令（<c>$env:X=1</c> / <c>set X=1</c> / <c>export X=1</c>）。</summary>
    private static bool IsAssignmentPrefix(string text) =>
        text.StartsWith("$env:", StringComparison.OrdinalIgnoreCase)
        || text.StartsWith("set ", StringComparison.OrdinalIgnoreCase)
        || text.StartsWith("export ", StringComparison.OrdinalIgnoreCase);

    /// <summary>从包装器参数里取出真正要执行的内容（<c>-Command</c> / <c>-c</c> / <c>/c</c> 之后整段）。</summary>
    private static string ExtractWrapperCommand(string rest, string executable) {
        var trimmed = rest.TrimStart();
        if (trimmed.Length == 0)
            return string.Empty;

        var isCmd = executable.Equals("cmd", StringComparison.OrdinalIgnoreCase);
        var index = 0;
        while (index < trimmed.Length) {
            var (token, next) = TakeTokenAt(trimmed, index);
            if (token.Length == 0)
                break;

            var isInline = isCmd
                ? token.Equals("/c", StringComparison.OrdinalIgnoreCase) || token.Equals("/k", StringComparison.OrdinalIgnoreCase)
                : token.Equals("-command", StringComparison.OrdinalIgnoreCase) || token.Equals("-c", StringComparison.OrdinalIgnoreCase);

            if (isInline)
                return Unquote(trimmed[next..].Trim());

            index = next;
        }

        // 没有内联命令：第一个参数是脚本/命令本体（pwsh script.ps1 / pwsh -File script.ps1）
        var (script, _) = TakeToken(trimmed);
        return Unquote(script);
    }

    /// <summary>取首 token 与剩余文本；引号包裹的 token 去掉引号。</summary>
    private static (string Token, string Remaining) TakeToken(string text) {
        var trimmed = text.TrimStart();
        if (trimmed.Length == 0)
            return (string.Empty, string.Empty);

        var (token, next) = TakeTokenAt(trimmed, 0);
        return (token, next >= trimmed.Length ? string.Empty : trimmed[next..]);
    }

    /// <summary>从下标开始取一个 token（引号包裹时取到配对引号）；返回 token 与下一 token 的起点。</summary>
    private static (string Token, int Next) TakeTokenAt(string text, int start) {
        if (start >= text.Length)
            return (string.Empty, text.Length);

        var quote = '\0';
        var builder = new StringBuilder();
        var index = start;

        while (index < text.Length) {
            var ch = text[index];
            if (quote != '\0') {
                if (ch == quote) {
                    quote = '\0';
                    index++;
                    break;
                }
                builder.Append(ch);
                index++;
                continue;
            }

            if (ch is '"' or '\'') {
                quote = ch;
                index++;
                continue;
            }

            if (char.IsWhiteSpace(ch))
                break;

            builder.Append(ch);
            index++;
        }

        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;

        return (builder.ToString(), index);
    }

    /// <summary>去外层引号 — <c>-Command "dotnet build x"</c> 的内容不该把引号带进队列。</summary>
    private static string Unquote(string text) {
        var trimmed = text.Trim();
        if (trimmed.Length >= 2
            && ((trimmed[0] == '"' && trimmed[^1] == '"') || (trimmed[0] == '\'' && trimmed[^1] == '\'')))
            return trimmed[1..^1].Trim();
        return trimmed;
    }

    /// <summary>可执行名 — 同时按 <c>\</c> 与 <c>/</c> 取尾段，去扩展名（跨平台路径都认）。</summary>
    private static string ExecutableName(string token) {
        var normalized = token.Trim().Trim('"', '\'');
        var slash = normalized.LastIndexOfAny(['\\', '/']);
        var name = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    /// <summary>全仓/分域编译脚本（<c>Build-AllDomains.ps1</c> 等）。</summary>
    private static bool IsBuildScript(string path) {
        var normalized = path.Trim().Trim('"', '\'');
        var slash = normalized.LastIndexOfAny(['\\', '/']);
        var name = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        return name.StartsWith("Build-", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);
    }
}
