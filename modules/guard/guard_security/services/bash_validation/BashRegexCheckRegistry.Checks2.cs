namespace JoinCode.Abstractions.Security.Shell;

public static partial class BashRegexCheckRegistry {
    private static BashSecurityResult CheckGitCommit(string command) {
        var trimmed = command.TrimStart();
        if (!trimmed.StartsWith("git ", StringComparison.OrdinalIgnoreCase)) return Safe();

        var restAfterGit = trimmed.AsSpan(4).TrimStart();
        if (!restAfterGit.StartsWith("commit ", StringComparison.OrdinalIgnoreCase)) return Safe();

        if (command.Contains('\\'))
            return Safe();

        var match = BashSecurityRegex.GitCommitMessageRegex().Match(command);
        if (!match.Success) return Safe();

        var quote = match.Groups[1].Value;
        var messageContent = match.Groups[2].Value;
        var remainder = match.Groups[3].Value;

        if (quote == "\"" && messageContent.Length > 0 &&
            BashSecurityRegex.CommandSubstitutionTokenRegex().IsMatch(messageContent))
            return Fail(BashSecurityCheckId.GitCommitSubstitution,
                "git commit消息包含命令替换模式");

        if (remainder.Length > 0 && BashSecurityRegex.CommitRemainderOperatorRegex().IsMatch(remainder))
            return Safe();

        if (remainder.Length > 0) {
            var unquotedRemainder = ExtractUnquotedSimple(remainder);
            if (unquotedRemainder.Contains('<') || unquotedRemainder.Contains('>'))
                return Safe();
        }

        if (messageContent.Length > 0 && messageContent.StartsWith('-'))
            return Fail(BashSecurityCheckId.ObfuscatedFlags,
                "命令包含引号内标志名", true);

        return Safe();
    }

    private static BashSecurityResult CheckNewlines(string command) {
        if (!command.Contains('\n') && !command.Contains('\r')) return Safe();

        var fullyUnquoted = ExtractFullyUnquoted(command);

        if (!fullyUnquoted.Contains('\n') && !fullyUnquoted.Contains('\r'))
            return Safe();

        if (HasNonContinuationNewline(fullyUnquoted))
            return Fail(BashSecurityCheckId.Newlines, "命令包含换行符，可能分隔多个命令");

        if (command.Contains('\r') && HasUnquotedCarriageReturn(command))
            return Fail(BashSecurityCheckId.Newlines, "命令包含回车符（\\r），shell解析器可能产生不同结果", true);

        return Safe();
    }

    private static bool HasNonContinuationNewline(string content) {
        for (var i = 0; i < content.Length; i++) {
            var c = content[i];
            if (c != '\n' && c != '\r') continue;

            if (i > 0 && content[i - 1] == '\\' && char.IsWhiteSpace(content[i - 2]))
                continue;

            for (var j = i + 1; j < content.Length; j++) {
                if (content[j] == '\n' || content[j] == '\r') break;
                if (!char.IsWhiteSpace(content[j]))
                    return true;
            }
        }
        return false;
    }

    private static BashSecurityResult CheckRedirections(string command) {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (c == '\\' && !inSingleQuote && i + 1 < command.Length) {
                i++;
                continue;
            }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }
            if (!inSingleQuote && !inDoubleQuote) {
                if (c == '<')
                    return Fail(BashSecurityCheckId.InputRedirection, "命令包含输入重定向（<），可能读取敏感文件");
                if (c == '>')
                    return Fail(BashSecurityCheckId.OutputRedirection, "命令包含输出重定向（>），可能写入任意文件");
            }
        }
        return Safe();
    }

    private static BashSecurityResult CheckCommentQuoteDesync(string command) {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];

            if (escaped) { escaped = false; continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }

            if (c == '#' && !inSingleQuote && !inDoubleQuote) {
                var lineEnd = command.IndexOf('\n', i);
                var commentSpan = lineEnd == -1
                    ? command.AsSpan(i + 1)
                    : command.AsSpan(i + 1, lineEnd - i - 1);
                if (commentSpan.Contains('\'') || commentSpan.Contains('"'))
                    return Fail(BashSecurityCheckId.CommentQuoteDesync,
                        "命令包含注释中引号字符，可能导致引号追踪失同步", true);
                if (lineEnd == -1) break;
                i = lineEnd;
            }
        }

        return Safe();
    }

    private static BashSecurityResult CheckQuotedNewline(string command) {
        if (!command.Contains('\n') || !command.Contains('#'))
            return Safe();

        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];

            if (escaped) { escaped = false; continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }

            if (c == '\n' && (inSingleQuote || inDoubleQuote)) {
                var lineStart = i + 1;
                var nextNewline = command.IndexOf('\n', lineStart);
                var lineEnd = nextNewline == -1 ? command.Length : nextNewline;
                var nextLineSpan = command.AsSpan(lineStart, lineEnd - lineStart);
                if (nextLineSpan.TrimStart().StartsWith('#'))
                    return Fail(BashSecurityCheckId.QuotedNewline,
                        "命令包含引号内换行后跟井号行，可能从基于行的权限检查中隐藏参数", true);
            }
        }

        return Safe();
    }

    private static bool HasUnquotedCarriageReturn(string command) {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];

            if (escaped) { escaped = false; continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }

            if (c == '\r' && !inDoubleQuote)
                return true;
        }

        return false;
    }

    private static bool IsEscapedAtPosition(string content, int pos) {
        var backslashCount = 0;
        var i = pos - 1;
        while (i >= 0 && content[i] == '\\') {
            backslashCount++;
            i--;
        }
        return backslashCount % 2 == 1;
    }

    private static string ExtractBaseCommand(string command) {
        var trimmed = command.Trim();
        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens) {
            if (BashSecurityRegex.EnvAssignmentPrefixRegex().IsMatch(token)) continue;
            if (CommandPrefixSkips.Contains(token)) continue;
            return token;
        }
        return "";
    }

    private static string ExtractFullyUnquoted(string command) {
        var result = new StringBuilder(command.Length);
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (escaped) { escaped = false; continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }
            if (!inSingleQuote && !inDoubleQuote) result.Append(c);
        }

        return result.ToString();
    }

    private static string ExtractWithDoubleQuotes(string command) {
        var result = new StringBuilder(command.Length);
        var inSingleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (escaped) { escaped = false; if (!inSingleQuote) result.Append(c); continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; if (!inSingleQuote) result.Append(c); continue; }
            if (c == '\'') { inSingleQuote = !inSingleQuote; continue; }
            if (!inSingleQuote) result.Append(c);
        }

        return result.ToString();
    }

    private static string ExtractUnquotedKeepQuoteChars(string command) {
        var result = new StringBuilder(command.Length);
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (escaped) { escaped = false; if (!inSingleQuote && !inDoubleQuote) result.Append(c); continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; if (!inSingleQuote && !inDoubleQuote) result.Append(c); continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; result.Append(c); continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; result.Append(c); continue; }
            if (!inSingleQuote && !inDoubleQuote) result.Append(c);
        }

        return result.ToString();
    }

    private static string ExtractUnquotedSimple(string text) {
        var result = new StringBuilder(text.Length);
        var inSQ = false;
        var inDQ = false;
        for (var i = 0; i < text.Length; i++) {
            var c = text[i];
            if (c == '\'' && !inDQ) { inSQ = !inSQ; continue; }
            if (c == '"' && !inSQ) { inDQ = !inDQ; continue; }
            if (!inSQ && !inDQ) result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>
    /// 判断命令是否为安全的 heredoc 形式 — 仅当命令为 $((cat &lt;&lt; ...)) 且 body 仅含安全字符时返回 true
    /// </summary>
    public static bool IsSafeHeredoc(string command) {
        if (!command.Contains("$(", StringComparison.Ordinal) || !command.Contains("<<", StringComparison.Ordinal))
            return false;
        var heredocPattern = BashSecurityRegex.SafeHeredocMarkerRegex();
        var safeHeredocs = FindSafeHeredocMarkers(command, heredocPattern);
        if (safeHeredocs.Count == 0) return false;
        var verified = new List<(int Start, int End)>();
        foreach (var (start, operatorEnd, delimiter, isDash) in safeHeredocs) {
            if (!TryVerifyHeredocRange(command, start, operatorEnd, delimiter, isDash, out var endPos)) return false;
            verified.Add((start, endPos));
        }
        for (var i = 0; i < verified.Count; i++) {
            for (var j = 0; j < verified.Count; j++) {
                if (i == j) continue;
                if (verified[j].Start > verified[i].Start && verified[j].Start < verified[i].End) return false;
            }
        }
        return IsSafeRemainingCommand(command, verified);
    }

    private static List<(int Start, int OperatorEnd, string Delimiter, bool IsDash)> FindSafeHeredocMarkers(string command, Regex heredocPattern) {
        var safeHeredocs = new List<(int Start, int OperatorEnd, string Delimiter, bool IsDash)>();
        foreach (Match match in heredocPattern.Matches(command)) {
            var delimiter = match.Groups[2].Value;
            if (string.IsNullOrEmpty(delimiter)) delimiter = match.Groups[3].Value;
            if (string.IsNullOrEmpty(delimiter)) continue;
            safeHeredocs.Add((match.Index, match.Index + match.Length, delimiter, match.Groups[1].Value == "-"));
        }
        return safeHeredocs;
    }

    private static bool TryVerifyHeredocRange(
        string command, int start, int operatorEnd, string delimiter, bool isDash, out int endPos) {
        endPos = 0;
        var afterOperator = command[operatorEnd..];
        var openLineEnd = afterOperator.IndexOf('\n');
        if (openLineEnd == -1) return false;
        if (!IsHorizontalWhitespaceOnly(afterOperator.AsSpan(0, openLineEnd))) return false;
        var bodyStart = operatorEnd + openLineEnd + 1;
        var bodyLines = command[bodyStart..].Split('\n');
        var closingLineIdx = -1;
        var closeParenLineIdx = -1;
        var closeParenColIdx = -1;
        for (var i = 0; i < bodyLines.Length; i++) {
            var rawLine = bodyLines[i];
            var line = isDash ? rawLine.TrimStart('\t') : rawLine;
            if (line == delimiter) {
                closingLineIdx = i;
                if (i + 1 >= bodyLines.Length) return false;
                if (!TryMatchLeadingWhitespaceCloseParen(bodyLines[i + 1], out var parenIndent)) return false;
                closeParenLineIdx = i + 1;
                closeParenColIdx = parenIndent;
                break;
            }
            if (line.StartsWith(delimiter, StringComparison.Ordinal)) {
                var afterDelim = line[delimiter.Length..];
                if (TryMatchLeadingWhitespaceCloseParen(afterDelim, out var parenIndent2)) {
                    closingLineIdx = i;
                    closeParenLineIdx = i;
                    var tabPrefixLength = isDash ? CountLeadingTabs(rawLine) : 0;
                    closeParenColIdx = tabPrefixLength + delimiter.Length + parenIndent2;
                    break;
                }
                if (afterDelim.Length > 0 && IsHeredocBadAfterDelimiterChar(afterDelim[0])) return false;
            }
        }
        if (closingLineIdx == -1) return false;
        endPos = bodyStart;
        for (var i = 0; i < closeParenLineIdx; i++) endPos += bodyLines[i].Length + 1;
        endPos += closeParenColIdx + 1;
        return true;
    }

    private static bool IsSafeRemainingCommand(string command, List<(int Start, int End)> verified) {
        var remaining = command;
        foreach (var (s, e) in verified.OrderByDescending(v => v.Start)) remaining = remaining[..s] + remaining[e..];
        var trimmedRemaining = remaining.Trim();
        if (trimmedRemaining.Length > 0) {
            var firstHeredocStart = verified.Min(v => v.Start);
            if (command[..firstHeredocStart].Trim().Length == 0) return false;
        }
        return IsSafeRemainingHeredocText(remaining);
    }

    private static BashSecurityResult CheckMalformedTokenInjection(string command) {
        if (!HasCommandSeparator(command))
            return Safe();

        if (HasMalformedTokens(command))
            return Fail(BashSecurityCheckId.MalformedTokenInjection,
                "命令包含畸形语法+命令分隔符，可能被误解析", true);

        return Safe();
    }

    private static bool HasCommandSeparator(string command) {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (escaped) { escaped = false; continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }

            if (!inSingleQuote && !inDoubleQuote) {
                if (c == ';') return true;
                if (c == '&' && i + 1 < command.Length && command[i + 1] == '&') return true;
                if (c == '|' && i + 1 < command.Length && command[i + 1] == '|') return true;
            }
        }

        return false;
    }

    private static bool HasMalformedTokens(string command) {
        var inSingle = false;
        var inDouble = false;
        var doubleCount = 0;
        var singleCount = 0;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (c == '\\' && !inSingle && i + 1 < command.Length) { i++; continue; }
            if (c == '"' && !inSingle) { doubleCount++; inDouble = !inDouble; } else if (c == '\'' && !inDouble) { singleCount++; inSingle = !inSingle; }
        }

        if (doubleCount % 2 != 0 || singleCount % 2 != 0) return true;

        var unquotedTokens = ExtractUnquotedTokens(command);
        foreach (var token in unquotedTokens) {
            var openBraces = 0; var closeBraces = 0;
            var openParens = 0; var closeParens = 0;
            var openBrackets = 0; var closeBrackets = 0;

            foreach (var ch in token) {
                switch (ch) {
                    case '{': openBraces++; break;
                    case '}': closeBraces++; break;
                    case '(': openParens++; break;
                    case ')': closeParens++; break;
                    case '[': openBrackets++; break;
                    case ']': closeBrackets++; break;
                }
            }

            if (openBraces != closeBraces || openParens != closeParens || openBrackets != closeBrackets)
                return true;
        }

        return false;
    }

    private static List<string> ExtractUnquotedTokens(string command) {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (escaped) { escaped = false; if (!inSingleQuote) current.Append(c); continue; }
            if (c == '\\' && !inSingleQuote) { escaped = true; continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }

            if (!inSingleQuote && !inDoubleQuote) {
                if (!(char.IsWhiteSpace(c) || c is ';' or '|' or '&')) {
                    current.Append(c);
                    continue;
                }
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
            }
        }

        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    /// <summary>是否仅由水平空白（空格/制表符）组成（等价 <c>^[ \t]*$</c>）。</summary>
    private static bool IsHorizontalWhitespaceOnly(ReadOnlySpan<char> text) {
        for (var i = 0; i < text.Length; i++) {
            if (text[i] != ' ' && text[i] != '\t') return false;
        }
        return true;
    }

    /// <summary>匹配 <c>^([ \t]*)\)</c> 并输出前导空白长度。</summary>
    private static bool TryMatchLeadingWhitespaceCloseParen(string text, out int indent) {
        var i = 0;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
        if (i < text.Length && text[i] == ')') {
            indent = i;
            return true;
        }
        indent = 0;
        return false;
    }

    /// <summary>前导制表符个数（等价 <c>^\t*</c> 匹配长度）。</summary>
    private static int CountLeadingTabs(string text) {
        var i = 0;
        while (i < text.Length && text[i] == '\t') i++;
        return i;
    }

    /// <summary>字符是否属于 heredoc 分隔符后禁止字符类 <c>[)}`|&amp;&lt;(]</c> 及 <c>&gt;</c>。</summary>
    private static bool IsHeredocBadAfterDelimiterChar(char c) =>
        c is ')' or '}' or '`' or '|' or '&' or ';' or '(' or '<' or '>';

    /// <summary>剩余命令安全字符集判定（等价 <c>^[a-zA-Z0-9 \t"'.\-/_@=,:+~]*$</c>）。</summary>
    private static bool IsSafeRemainingHeredocText(string text) {
        for (var i = 0; i < text.Length; i++) {
            var c = text[i];
            if (char.IsAsciiLetterOrDigit(c)) continue;
            if (c is ' ' or '\t' or '"' or '\'' or '.' or '-' or '/' or '_' or '@' or '=' or ',' or ':' or '+' or '~') continue;
            return false;
        }
        return true;
    }
}
