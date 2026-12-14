namespace Tools.Handlers;

/// <summary>
/// PowerShell 删除针对性防御 — ADR 0213。
/// <para>
/// 依据 PowerShell 5.1 与 7.x 的已知差异做宿主侧校验：
/// <list type="bullet">
/// <item>5.1（<c>powershell.exe</c>）一律拒绝删除命令：<c>-LiteralPath</c> 通配符 bug、删除异步语义、递归行为均不可控；</item>
/// <item><c>-Recurse</c> 与 <c>-Include</c>/<c>-Filter</c>/<c>-Exclude</c> 组合会误删目录本身（PowerShell #16153）；</item>
/// <item>删除目标含通配符（<c>*</c>/<c>?</c>）一律拒绝，要求字面路径；</item>
/// <item>PowerShell 删除命令要求显式 <c>-LiteralPath</c>，禁止位置参数路径。</item>
/// </list>
/// <c>.ps1</c> 脚本无法静态证明无删除，命中删除 cmdlet 即拒绝（后续切片改为签名脚本）。
/// </para>
/// </summary>
internal static class PowerShellDeletionGuard {
    private static readonly FrozenSet<string> DeletionCommands = new[] {
        "remove-item", "rm", "del", "erase", "rmdir", "rd",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> RecursiveFlags = new[] {
        "-recurse", "-r", "/s",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> FilterFlags = new[] {
        "-include", "-filter", "-exclude",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> ScriptDeletionTokens = new[] {
        "remove-item", " rm ", " rm-", "del ", "erase ", "rmdir", " rd ", "rd /s",
        "[system.io.directory]::delete", "[system.io.file]::delete",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>校验 PowerShell 删除命令；非删除命令返回 null。</summary>
    /// <param name="command">PowerShell 命令文本。</param>
    /// <param name="shellPath">实际执行器路径（用于识别 5.1）。</param>
    /// <returns>拒绝消息；放行返回 null。</returns>
    internal static string? Validate(string command, string shellPath) {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var tokens = Tokenize(command);
        if (!ContainsDeletionCommand(tokens)) return null;

        var executable = Path.GetFileName(shellPath);
        if (string.IsNullOrWhiteSpace(executable)) {
            return "⛔ PowerShell 删除被阻断：执行器路径不可用，无法确认版本。请安装 pwsh 7.4+ 或改用 delete_path（默认软删除到 .jcc/trash）。";
        }
        if (executable.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)) {
            return "⛔ PowerShell 删除被阻断：当前执行器是 Windows PowerShell 5.1（powershell.exe）。"
                + "删除命令只允许在 pwsh 7.4+ 下执行；请安装 PowerShell 7 或改用 delete_path（默认软删除到 .jcc/trash）。";
        }

        var hasRecursive = tokens.Any(static token => RecursiveFlags.Contains(token));
        var hasFilter = tokens.Any(static token => FilterFlags.Contains(token));
        if (hasRecursive && hasFilter) {
            return "⛔ PowerShell 删除被阻断：-Recurse 与 -Include/-Filter/-Exclude 组合会误删目录本身（PowerShell #16153）。"
                + "请改用 delete_path 工具做结构化删除。";
        }

        if (tokens.Any(static token => token.Contains('*') || token.Contains('?'))) {
            return "⛔ PowerShell 删除被阻断：删除目标含通配符（* 或 ?），无法保证只删预期对象。"
                + "请提供字面路径并使用 delete_path（默认软删除到 .jcc/trash）。";
        }

        if (!tokens.Any(static token => token.Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase))
            && IsPowerShellCmdlet(tokens)) {
            return "⛔ PowerShell 删除被阻断：删除命令必须显式使用 -LiteralPath（禁止位置参数/通配符路径）。"
                + "请改用 delete_path 工具做结构化删除。";
        }

        return null;
    }

    /// <summary>扫描 .ps1 脚本内容中的删除指令；命中即拒绝。</summary>
    /// <param name="scriptText">脚本全文。</param>
    /// <param name="scriptPath">脚本路径（用于消息）。</param>
    /// <returns>拒绝消息；未命中返回 null。</returns>
    internal static string? ScanScript(string scriptText, string scriptPath) {
        if (string.IsNullOrWhiteSpace(scriptText)) return null;
        var normalized = " " + scriptText.ToLowerInvariant() + " ";
        foreach (var token in ScriptDeletionTokens) {
            if (normalized.Contains(token, StringComparison.OrdinalIgnoreCase)) {
                return $"⛔ PowerShell 脚本被阻断：脚本 '{scriptPath}' 命中删除指令 '{token.Trim()}'。"
                    + "脚本内容无法静态证明删除范围；请改用 delete_path（默认软删除到 .jcc/trash）。";
            }
        }
        return null;
    }

    private static bool ContainsDeletionCommand(IReadOnlyList<string> tokens) =>
        tokens.Any(static token => DeletionCommands.Contains(token.Trim('"', '\'')));

    private static bool IsPowerShellCmdlet(IReadOnlyList<string> tokens) =>
        tokens.Any(static token =>
            token.Equals("remove-item", StringComparison.OrdinalIgnoreCase)
            || token.Equals("rm", StringComparison.OrdinalIgnoreCase)
            || token.Equals("ri", StringComparison.OrdinalIgnoreCase)
            || token.Equals("del", StringComparison.OrdinalIgnoreCase)
            || token.Equals("erase", StringComparison.OrdinalIgnoreCase)
            || token.Equals("rmdir", StringComparison.OrdinalIgnoreCase)
            || token.Equals("rd", StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<string> Tokenize(string command) {
        var result = new List<string>();
        var current = new StringBuilder();
        var quote = '\0';
        foreach (var c in command) {
            if (quote != '\0') {
                if (c == quote) quote = '\0';
                else current.Append(c);
                continue;
            }
            if (c is '"' or '\'') {
                quote = c;
                continue;
            }
            if (char.IsWhiteSpace(c)) {
                if (current.Length > 0) {
                    result.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }
}