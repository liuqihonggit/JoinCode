namespace JoinCode.Abstractions.Security.Shell;

public static partial class BashRegexCheckRegistry {
    private static BashSecurityResult Fail(BashSecurityCheckId checkId, string message, bool isMisparsing = false)
        => new(false, checkId, message, isMisparsing);

    private static BashSecurityResult Safe()
        => new(true);

    private static bool HasUnescapedChar(string content, char ch) {
        var i = 0;
        while (i < content.Length) {
            if (content[i] == '\\' && i + 1 < content.Length) {
                i += 2;
                continue;
            }
            if (content[i] == ch) return true;
            i++;
        }
        return false;
    }

    private static bool HasBackslashEscapedWhitespace(string command) {
        var inSingleQuote = false;
        var inDoubleQuote = false;

        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (c == '\\' && !inSingleQuote) {
                if (!inDoubleQuote && i + 1 < command.Length && (command[i + 1] == ' ' || command[i + 1] == '\t'))
                    return true;
                i++;
                continue;
            }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
        }

        return false;
    }

    private static bool HasBackslashEscapedOperator(string command) {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        for (var i = 0; i < command.Length; i++) {
            var c = command[i];
            if (c == '\\' && !inSingleQuote) {
                if (!inDoubleQuote && i + 1 < command.Length && ShellOperators.Contains(command[i + 1]))
                    return true;
                i++;
                continue;
            }
            if (c == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (c == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }
        }
        return false;
    }

    private static BashSecurityResult CheckBraceExpansion(string command) {
        var fullyUnquoted = ExtractFullyUnquoted(command);

        var unescapedOpenBraces = 0;
        var unescapedCloseBraces = 0;
        for (var i = 0; i < fullyUnquoted.Length; i++) {
            if (fullyUnquoted[i] == '{' && !IsEscapedAtPosition(fullyUnquoted, i))
                unescapedOpenBraces++;
            else if (fullyUnquoted[i] == '}' && !IsEscapedAtPosition(fullyUnquoted, i))
                unescapedCloseBraces++;
        }

        if (unescapedOpenBraces > 0 && unescapedCloseBraces > unescapedOpenBraces)
            return Fail(BashSecurityCheckId.BraceExpansion,
                "命令包含引号剥离后多余闭合花括号，可能存在花括号展开混淆", true);

        if (unescapedOpenBraces > 0 && Regex.IsMatch(command, @"['""][{}]['""]"))
            return Fail(BashSecurityCheckId.BraceExpansion,
                "命令包含花括号上下文中的引号花括号字符（潜在花括号展开混淆）", true);

        for (var i = 0; i < fullyUnquoted.Length; i++) {
            if (fullyUnquoted[i] != '{') continue;
            if (IsEscapedAtPosition(fullyUnquoted, i)) continue;

            var depth = 1;
            var matchingClose = -1;
            for (var j = i + 1; j < fullyUnquoted.Length; j++) {
                if (fullyUnquoted[j] == '{' && !IsEscapedAtPosition(fullyUnquoted, j)) depth++;
                else if (fullyUnquoted[j] == '}' && !IsEscapedAtPosition(fullyUnquoted, j)) {
                    depth--;
                    if (depth == 0) {
                        matchingClose = j;
                        break;
                    }
                }
            }

            if (matchingClose == -1) continue;

            var innerDepth = 0;
            for (var k = i + 1; k < matchingClose; k++) {
                var ch = fullyUnquoted[k];
                if (ch == '{' && !IsEscapedAtPosition(fullyUnquoted, k)) innerDepth++;
                else if (ch == '}' && !IsEscapedAtPosition(fullyUnquoted, k)) innerDepth--;
                else if (innerDepth == 0) {
                    if (ch == ',' || (ch == '.' && k + 1 < matchingClose && fullyUnquoted[k + 1] == '.'))
                        return Fail(BashSecurityCheckId.BraceExpansion,
                            "命令包含花括号展开，可能改变命令解析", true);
                }
            }
        }

        return Safe();
    }

    private static BashSecurityResult CheckObfuscatedFlags(string command) {
        var baseCmd = ExtractBaseCommand(command);
        var hasShellOps = Regex.IsMatch(command, @"[|&;]");

        if (baseCmd.Equals("echo", StringComparison.OrdinalIgnoreCase) && !hasShellOps)
            return Safe();

        if (Regex.IsMatch(command, @"\$'[^']*'"))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含ANSI-C引用，可能隐藏字符", true);

        if (Regex.IsMatch(command, @"\$""[^""]*"""))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含Locale引用，可能隐藏字符", true);

        if (Regex.IsMatch(command, @"\$['""]{2}\s*-"))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含空特殊引号+破折号（潜在绕过）", true);

        if (Regex.IsMatch(command, @"(?:^|\s)(?:''|"""")+\s*-"))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含空引号+破折号（潜在绕过）", true);

        if (Regex.IsMatch(command, @"(?:""""|'')+['""]-"))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含空引号对+引号内破折号（潜在标志混淆）", true);

        if (Regex.IsMatch(command, @"(?:^|\s)['""]{3,}"))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含连续引号字符（潜在混淆）", true);

        var quoteScanResult = ScanForQuotedFlags(command, baseCmd);
        if (!quoteScanResult.IsSafe) return quoteScanResult;

        var fullyUnquoted = ExtractFullyUnquoted(command);
        if (Regex.IsMatch(fullyUnquoted, @"\s['""]-"))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含引号内标志名", true);

        if (Regex.IsMatch(fullyUnquoted, @"['""]{2}-"))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含引号内标志名", true);

        return Safe();
    }

    private static BashSecurityResult ScanForQuotedFlags(string command, string baseCmd) {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var i = 0; i < command.Length - 1; i++) {
            var currentChar = command[i];
            var nextChar = command[i + 1];

            if (escaped) { escaped = false; continue; }
            if (currentChar == '\\' && !inSingleQuote) { escaped = true; continue; }
            if (currentChar == '\'' && !inDoubleQuote) { inSingleQuote = !inSingleQuote; continue; }
            if (currentChar == '"' && !inSingleQuote) { inDoubleQuote = !inDoubleQuote; continue; }
            if (inSingleQuote || inDoubleQuote) continue;

            if (char.IsWhiteSpace(currentChar) && nextChar is '\'' or '"' or '`') {
                var quotedResult = CheckQuotedFlagSegment(command, i, nextChar);
                if (quotedResult is not null) return quotedResult;
            }
            if (char.IsWhiteSpace(currentChar) && nextChar == '-') {
                var dashResult = CheckDashFlagSegment(command, i, baseCmd);
                if (dashResult is not null) return dashResult;
            }
        }
        return Safe();
    }

    private static BashSecurityResult? CheckQuotedFlagSegment(string command, int i, char quoteChar) {
        var j = i + 2;
        var insideQuoteBuilder = new StringBuilder();
        while (j < command.Length && command[j] != quoteChar) {
            insideQuoteBuilder.Append(command[j]);
            j++;
        }
        var insideQuote = insideQuoteBuilder.ToString();
        var charAfterQuote = j + 1 < command.Length ? command[j + 1] : (char?)null;
        var hasFlagCharsInside = Regex.IsMatch(insideQuote, @"^-+[a-zA-Z0-9$`]");
        var hasFlagCharsContinuing = charAfterQuote.HasValue &&
            Regex.IsMatch(insideQuote, @"^-+$") &&
            Regex.IsMatch(charAfterQuote.GetValueOrDefault().ToString(), @"[a-zA-Z0-9\\${`-]");
        var hasFlagCharsInNextQuote = (insideQuote == "" || Regex.IsMatch(insideQuote, @"^-+$")) &&
            charAfterQuote is not null &&
            (charAfterQuote is '\'' or '"' or '`') &&
            CheckChainedQuoteFlags(command, j + 1, insideQuote);
        if (j < command.Length && command[j] == quoteChar &&
            (hasFlagCharsInside || hasFlagCharsContinuing || hasFlagCharsInNextQuote)) {
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含引号内标志名", true);
        }
        return null;
    }

    private static BashSecurityResult? CheckDashFlagSegment(string command, int i, string baseCmd) {
        var j = i + 1;
        var flagContentBuilder = new StringBuilder();
        while (j < command.Length) {
            var flagChar = command[j];
            if (char.IsWhiteSpace(flagChar) || flagChar == '=') break;
            if (flagChar is not '\'' and not '"' and not '`') {
                flagContentBuilder.Append(flagChar);
                j++;
                continue;
            }
            if (baseCmd.Equals("cut", StringComparison.OrdinalIgnoreCase) &&
                flagContentBuilder.ToString() == "-d") break;
            if (j + 1 < command.Length &&
                !Regex.IsMatch(command[j + 1].ToString(), @"[a-zA-Z0-9_'""-]")) break;
            flagContentBuilder.Append(flagChar);
            j++;
        }
        var flagContent = flagContentBuilder.ToString();
        if (flagContent.Contains('\'') || flagContent.Contains('"'))
            return Fail(BashSecurityCheckId.ObfuscatedFlags, "命令包含引号内标志名", true);
        return null;
    }

    private static bool CheckChainedQuoteFlags(string command, int startPos, string initialContent) {
        var pos = startPos;
        var combinedBuilder = new StringBuilder(initialContent);

        while (pos < command.Length && (command[pos] is '\'' or '"' or '`')) {
            var segQuote = command[pos];
            var end = pos + 1;
            while (end < command.Length && command[end] != segQuote)
                end++;

            var segment = command.Substring(pos + 1, end - pos - 1);
            var priorLength = combinedBuilder.Length;
            combinedBuilder.Append(segment);
            var combinedContent = combinedBuilder.ToString();

            if (Regex.IsMatch(combinedContent, @"^-+[a-zA-Z0-9$`]")) return true;

            var priorContent = priorLength > 0
                ? combinedContent[..priorLength]
                : combinedContent;
            if (Regex.IsMatch(priorContent, @"^-+$") && Regex.IsMatch(segment, @"[a-zA-Z0-9$`]"))
                return true;

            if (end >= command.Length) break;
            pos = end + 1;
        }

        var finalContent = combinedBuilder.ToString();
        if (pos >= command.Length || !Regex.IsMatch(command[pos].ToString(), @"[a-zA-Z0-9\\${`-]"))
            return false;

        if (Regex.IsMatch(finalContent, @"^-")) return true;

        if (Regex.IsMatch(finalContent, @"^-+$") || finalContent == "") {
            if (command[pos] == '-') return true;
            if (finalContent != "" && Regex.IsMatch(command[pos].ToString(), @"[a-zA-Z0-9\\${`]"))
                return true;
        }

        return false;
    }

    private static BashSecurityResult CheckShellMetacharacters(string command) {
        var unquotedContent = ExtractWithDoubleQuotes(command);
        var message = "命令参数中包含Shell元字符（;、|或&）";

        if (Regex.IsMatch(unquotedContent, @"(?:^|\s)[""'][^""']*[;&][^""']*[""'](?:\s|$)"))
            return Fail(BashSecurityCheckId.ShellMetacharacters, message);

        if (Regex.IsMatch(unquotedContent, @"-name\s+[""'][^""']*[;|&][^""']*[""']") ||
            Regex.IsMatch(unquotedContent, @"-path\s+[""'][^""']*[;|&][^""']*[""']") ||
            Regex.IsMatch(unquotedContent, @"-iname\s+[""'][^""']*[;|&][^""']*[""']"))
            return Fail(BashSecurityCheckId.ShellMetacharacters, message);

        if (Regex.IsMatch(unquotedContent, @"-regex\s+[""'][^""']*[;&][^""']*[""']"))
            return Fail(BashSecurityCheckId.ShellMetacharacters, message);

        return Safe();
    }

    private static BashSecurityResult CheckDangerousVariables(string command) {
        var fullyUnquoted = ExtractFullyUnquoted(command);

        if (Regex.IsMatch(fullyUnquoted, @"[<>|]\s*\$[A-Za-z_]") ||
            Regex.IsMatch(fullyUnquoted, @"\$[A-Za-z_][A-Za-z0-9_]*\s*[|<>]"))
            return Fail(BashSecurityCheckId.DangerousVariables,
                "命令包含重定向或管道上下文中的变量（危险变量上下文）");

        return Safe();
    }

    private static BashSecurityResult CheckMidWordHash(string command) {
        var unquotedKeepQuoteChars = ExtractUnquotedKeepQuoteChars(command);

        if (HasMidWordHash(unquotedKeepQuoteChars))
            return Fail(BashSecurityCheckId.MidWordHash,
                "命令包含词中#，shell-quote与bash解析不同", true);

        var joined = JoinContinuations(unquotedKeepQuoteChars);
        if (HasMidWordHash(joined))
            return Fail(BashSecurityCheckId.MidWordHash,
                "命令包含词中#（续行合并后），shell-quote与bash解析不同", true);

        return Safe();
    }

    private static bool HasMidWordHash(string content) {
        for (var i = 1; i < content.Length; i++) {
            if (content[i] != '#') continue;
            if (!char.IsWhiteSpace(content[i - 1])) continue;

            if (i >= 2 && content[i - 2] == '$' && content[i - 1] == '{')
                continue;

            return true;
        }
        return false;
    }

    private static string JoinContinuations(string content) {
        var result = new StringBuilder(content.Length);
        var i = 0;
        while (i < content.Length) {
            if (content[i] == '\\' && i + 1 < content.Length && content[i + 1] == '\n') {
                var backslashCount = 1;
                var j = i + 2;
                while (j + 1 < content.Length && content[j] == '\\' && content[j + 1] == '\n') {
                    backslashCount++;
                    j += 2;
                }
                if (backslashCount % 2 == 1) {
                    for (var k = 0; k < backslashCount - 1; k++)
                        result.Append('\\');
                } else {
                    for (var k = 0; k < backslashCount; k++)
                        result.Append('\\');
                    result.Append('\n');
                }
                i = j;
            } else {
                result.Append(content[i]);
                i++;
            }
        }
        return result.ToString();
    }

}
