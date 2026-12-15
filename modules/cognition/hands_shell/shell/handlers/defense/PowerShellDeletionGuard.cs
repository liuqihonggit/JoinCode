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
        "remove-item", "rm", "ri", "del", "erase", "rmdir", "rd",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> EncodedCommandFlags = new[] {
        "-encodedcommand", "-enc",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> FileScriptFlags = new[] {
        "-file",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> RecursiveFlags = new[] {
        "-recurse", "-r", "/s",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> FilterFlags = new[] {
        "-include", "-filter", "-exclude",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>扫描脚本中的删除指令别名 — 防止 ri/rm 等 PowerShell 别名绕过。</summary>
    private static readonly FrozenSet<string> ScriptDeletionTokens = new[] {
        "remove-item", " rm ", " rm-", " ri ", "del ", "erase ", "rmdir", " rd ", "rd /s",
        "[system.io.directory]::delete", "[system.io.file]::delete",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>校验 PowerShell 删除命令；非删除命令返回 null。</summary>
    /// <param name="command">PowerShell 命令文本。</param>
    /// <param name="shellPath">实际执行器路径（仅用于消息）。</param>
    /// <returns>拒绝消息；非删除命令返回 null。</returns>
    internal static string? Validate(string command, string shellPath) {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var tokens = Tokenize(command);
        if (ContainsEncodedCommand(tokens)) {
            return "⛔ PowerShell -EncodedCommand 被阻断：编码脚本无法静态核验是否包含删除指令。"
                + "请改用 delete_path（结构化删除），或执行可读的 .ps1 脚本。";
        }
        if (!ContainsDeletionCommand(tokens)) return null;

        // Windows 裸跑无可靠沙箱：PowerShell 删除一律直拦（ADR 0214），不区分版本与参数组合。
        var detail = BuildDeletionDetail(tokens, shellPath);
        return "⛔ PowerShell 删除被阻断：" + detail
            + "。Windows 下 PowerShell 递归/通配符/异步删除语义不可控，请改用 delete_path（结构化删除，默认软删除到 .jcc/trash）。";
    }

    /// <summary>从 <c>-File</c> 参数中读取脚本路径；非脚本执行返回 null。</summary>
    internal static string? FindScriptPath(string command) {
        var tokens = Tokenize(command);
        for (var i = 0; i < tokens.Count - 1; i++) {
            if (FileScriptFlags.Contains(tokens[i].Trim('"', '\''))) return tokens[i + 1];
        }
        return null;
    }

    private static bool ContainsEncodedCommand(IReadOnlyList<string> tokens) =>
        tokens.Any(static token => EncodedCommandFlags.Contains(token.Trim('"', '\'')));

    /// <summary>给出具体的命中原因，便于执行 AI 调整方案（不作为放行依据）。</summary>
    private static string BuildDeletionDetail(IReadOnlyList<string> tokens, string shellPath) {
        var executable = Path.GetFileName(shellPath);
        if (string.IsNullOrWhiteSpace(executable)) return "执行器路径不可用，无法确认版本";
        if (executable.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)) {
            return "当前执行器是 Windows PowerShell 5.1（powershell.exe）";
        }

        var hasRecursive = tokens.Any(static token => RecursiveFlags.Contains(token));
        var hasFilter = tokens.Any(static token => FilterFlags.Contains(token));
        if (hasRecursive && hasFilter) return "-Recurse 与 -Include/-Filter/-Exclude 组合会误删目录本身（PowerShell #16153）";
        if (tokens.Any(static token => token.Contains('*') || token.Contains('?'))) return "删除目标含通配符（* 或 ?），无法保证只删预期对象";
        if (!tokens.Any(static token => token.Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase)) && IsPowerShellCmdlet(tokens)) {
            return "删除命令未使用 -LiteralPath（位置参数路径不可靠）";
        }
        return "PowerShell 删除在任何版本下都不作为删除主通道";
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