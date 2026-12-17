namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS AST 解析器 — spawn pwsh 子进程调用 Parser.ParseInput，解析 JSON 输出
/// 对齐 TS: parser.ts — 同样的架构，进程外解析，AOT 兼容
/// </summary>
public static partial class PsAstParser {
    private static readonly string ParseScriptBody = BuildParseScript();
    private static string? _cachedPwshPath;

    private static readonly int MaxCacheSize = FeatureFlagCatalog.GetInt("PsAstParser.MaxCacheSize"); // yaml默认 256
    private static ImmutableHamT<string, PsParsedCommand> ParseCache = ImmutableHamT<string, PsParsedCommand>.Empty;

    // 词表数据见 resources/guard/ps_ast_parser.yml
    private static FrozenSet<string> TransientErrorIds => PsAstParserData.Default.TransientErrorIds;

    /// <summary>
    /// 解析 PS 命令为结构化结果
    /// </summary>
    public static PsParsedCommand Parse(string command, IProcessService? processService = null) {
        if (string.IsNullOrWhiteSpace(command)) {
            return new PsParsedCommand {
                Valid = false,
                OriginalCommand = command,
            };
        }

        if (ParseCache.TryGetValue(command, out var cached)) {
            return cached;
        }

        var result = ParseCore(command, processService);

        if (ShouldCache(result)) {
            if (ParseCache.Count >= MaxCacheSize) {
                Interlocked.Exchange(ref ParseCache, ImmutableHamT<string, PsParsedCommand>.Empty);
            }
            while (true) {
                var current = ParseCache;
                var updated = current.SetItem(command, result);
                if (Interlocked.CompareExchange(ref ParseCache, updated, current) == current) break;
            }
        }

        return result;
    }

    private static bool ShouldCache(PsParsedCommand result) {
        if (result.Valid) return true;
        if (result.Errors is { Length: > 0 } && TransientErrorIds.Contains(result.Errors[0].ErrorId)) {
            return false;
        }
        return true;
    }

    private static PsParsedCommand ParseCore(string command, IProcessService? processService = null) {
        var pwshPath = FindPwshPath();
        if (pwshPath is null) {
            return new PsParsedCommand {
                Valid = false, OriginalCommand = command,
                Errors = [new PsParseError { Message = "PowerShell not found", ErrorId = "NoPwsh" }],
            };
        }
        try {
            var encodedCommand = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command));
            var scriptEncoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ParseScriptBody));
            return processService is not null
                ? ParseViaProcessService(command, pwshPath, encodedCommand, scriptEncoded, processService)
                : ParseViaDirectProcess(command, pwshPath, encodedCommand, scriptEncoded);
        } catch (Exception ex) {
            return new PsParsedCommand {
                Valid = false, OriginalCommand = command,
                Errors = [new PsParseError { Message = ex.Message, ErrorId = "ParseException" }],
            };
        }
    }

    private static PsParsedCommand ParseViaProcessService(
        string command, string pwshPath, string encodedCommand, string scriptEncoded, IProcessService processService) {
        var options = new ProcessOptions {
            FileName = pwshPath,
            ArgumentList = ["-NoProfile", "-NonInteractive", "-NoLogo", "-EncodedCommand", scriptEncoded],
            TimeoutMs = 5000,
            EnvironmentVariables = new Dictionary<string, string> { ["EncodedCommand"] = encodedCommand }
        };
        var result = processService.ExecuteAsync(options).GetAwaiter().GetResult();  // style-allow: sync-block — 同步解析契约: PowerShell AST 解析 API 为同步
        if (result.ExitCode == -1) {
            return new PsParsedCommand {
                Valid = false, OriginalCommand = command,
                Errors = [new PsParseError { Message = "pwsh parse process timed out", ErrorId = "ProcessTimeout" }],
            };
        }
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput)) {
            return new PsParsedCommand {
                Valid = false, OriginalCommand = command,
                Errors = [new PsParseError { Message = $"pwsh parse process failed: {result.StandardError}", ErrorId = "ProcessFailed" }],
            };
        }
        return DeserializeParsedCommand(result.StandardOutput, command);
    }

    private static PsParsedCommand ParseViaDirectProcess(
        string command, string pwshPath, string encodedCommand, string scriptEncoded) {
        var startInfo = new System.Diagnostics.ProcessStartInfo {
            FileName = pwshPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(scriptEncoded);
        startInfo.EnvironmentVariables["EncodedCommand"] = encodedCommand;
        using var process = System.Diagnostics.Process.Start(startInfo);
        if (process is null) {
            return new PsParsedCommand {
                Valid = false, OriginalCommand = command,
                Errors = [new PsParseError { Message = "Failed to start pwsh process", ErrorId = "ProcessStartFailed" }],
            };
        }
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(5000);
        if (!process.HasExited) {
            process.Kill();
            return new PsParsedCommand {
                Valid = false, OriginalCommand = command,
                Errors = [new PsParseError { Message = "pwsh parse process timed out", ErrorId = "ProcessTimeout" }],
            };
        }
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout)) {
            return new PsParsedCommand {
                Valid = false, OriginalCommand = command,
                Errors = [new PsParseError { Message = $"pwsh parse process failed: {stderr}", ErrorId = "ProcessFailed" }],
            };
        }
        return DeserializeParsedCommand(stdout, command);
    }

    /// <summary>
    /// 获取所有命令元素（跨所有语句、管道段、嵌套命令）
    /// </summary>
    public static List<PsCommandElement> GetAllCommands(PsParsedCommand parsed) {
        var commands = new List<PsCommandElement>();

        foreach (var stmt in parsed.Statements) {
            commands.AddRange(stmt.Commands);
            commands.AddRange(stmt.NestedCommands);
        }

        return commands;
    }

    /// <summary>
    /// 获取所有命令名（小写，用于大小写不敏感匹配）
    /// </summary>
    public static List<string> GetAllCommandNames(PsParsedCommand parsed) {
        var names = new List<string>();
        foreach (var cmd in GetAllCommands(parsed)) {
            names.Add(cmd.Name.ToLowerInvariant());
        }
        return names;
    }

    /// <summary>
    /// 检查是否存在指定名称的命令（支持别名解析）
    /// </summary>
    public static bool HasCommandNamed(PsParsedCommand parsed, string name) {
        var lowerName = name.ToLowerInvariant();
        foreach (var cmdName in GetAllCommandNames(parsed)) {
            if (cmdName == lowerName) return true;

            if (PsAliases.TryResolve(cmdName, out var canonical) &&
                canonical.Equals(lowerName, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }

            if (PsAliases.TryResolve(lowerName, out var canonical2) &&
                canonical2.Equals(cmdName, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 获取所有变量引用
    /// </summary>
    public static List<PsVariable> GetVariables(PsParsedCommand parsed) {
        return [.. parsed.Variables];
    }

    /// <summary>
    /// 按作用域过滤变量（如 "env" 过滤 $env:PATH）
    /// </summary>
    public static List<PsVariable> GetVariablesByScope(PsParsedCommand parsed, string scope) {
        var prefix = scope.ToLowerInvariant() + ":";
        return parsed.Variables.Where(v => v.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// 推导安全标志 — 从解析结果中提取
    /// </summary>
    public static PsSecurityFlags DeriveSecurityFlags(PsParsedCommand parsed) {
        bool hasSubExpr = false, hasScriptBlocks = false, hasSplatting = false;
        bool hasExpandableStrings = false, hasMemberInvocations = false, hasAssignments = false;

        foreach (var stmt in parsed.Statements) {
            if (stmt.SecurityPatterns is not null) {
                if (stmt.SecurityPatterns.HasSubExpressions) hasSubExpr = true;
                if (stmt.SecurityPatterns.HasScriptBlocks) hasScriptBlocks = true;
                if (stmt.SecurityPatterns.HasExpandableStrings) hasExpandableStrings = true;
                if (stmt.SecurityPatterns.HasMemberInvocations) hasMemberInvocations = true;
            }

            foreach (var cmd in stmt.Commands) {
                foreach (var et in cmd.ElementTypes) {
                    switch (et) {
                        case PsElementType.SubExpression: hasSubExpr = true; break;
                        case PsElementType.ScriptBlock: hasScriptBlocks = true; break;
                        case PsElementType.ExpandableString: hasExpandableStrings = true; break;
                        case PsElementType.MemberInvocation: hasMemberInvocations = true; break;
                    }
                }
            }

            if (stmt.StatementType is "AssignmentStatementAst") hasAssignments = true;

            foreach (var v in parsed.Variables) {
                if (v.IsSplatted) hasSplatting = true;
            }
        }

        return new PsSecurityFlags {
            HasSubExpressions = hasSubExpr,
            HasScriptBlocks = hasScriptBlocks,
            HasSplatting = hasSplatting,
            HasExpandableStrings = hasExpandableStrings,
            HasMemberInvocations = hasMemberInvocations,
            HasAssignments = hasAssignments,
            HasStopParsing = parsed.HasStopParsing,
        };
    }

    /// <summary>
    /// 检查参数是否匹配指定参数名（支持缩写）
    /// </summary>
    public static bool CommandHasArgAbbreviation(PsCommandElement cmd, string fullParam, string minPrefix) {
        var lowerFull = fullParam.ToLowerInvariant();
        var lowerMin = minPrefix.ToLowerInvariant();

        foreach (var arg in cmd.Args) {
            var colonIdx = arg.IndexOf(':', 1);
            var paramPart = colonIdx > 0 ? arg[..colonIdx] : arg;

            var lower = paramPart.Replace("`", "").ToLowerInvariant();

            if (lower.StartsWith(lowerMin) &&
                lowerFull.StartsWith(lower) &&
                lower.Length <= lowerFull.Length) {
                return true;
            }
        }
        return false;
    }

    // 词表数据见 resources/guard/ps_ast_parser.yml
    private static FrozenSet<char> AltParamPrefixes => PsAstParserData.Default.AltParamPrefixes;

    /// <summary>
    /// 检查参数是否匹配指定参数名（支持缩写与替代前缀 /、–、—、―）
    /// </summary>
    public static bool PsHasParamAbbreviation(PsCommandElement cmd, string fullParam, string minPrefix) {
        if (CommandHasArgAbbreviation(cmd, fullParam, minPrefix)) {
            return true;
        }

        var normalizedArgs = cmd.Args.Select(a =>
            a.Length > 0 && AltParamPrefixes.Contains(a[0]) ? "-" + a[1..] : a).ToArray();

        var normalizedCmd = new PsCommandElement {
            Name = cmd.Name,
            NameType = cmd.NameType,
            Args = [.. normalizedArgs],
            ElementTypes = cmd.ElementTypes,
            Text = cmd.Text,
            Redirections = cmd.Redirections,
        };
        return CommandHasArgAbbreviation(normalizedCmd, fullParam, minPrefix);
    }

    /// <summary>
    /// 判断是否为 PS 可执行文件名
    /// </summary>
    public static bool IsPowerShellExecutable(string name) {
        var lower = name.ToLowerInvariant();
        if (PsExecutableNames.Contains(lower)) return true;

        var lastSep = Math.Max(lower.LastIndexOf('/'), lower.LastIndexOf('\\'));
        if (lastSep >= 0) {
            return PsExecutableNames.Contains(lower[(lastSep + 1)..]);
        }
        return false;
    }

    // 词表数据见 resources/guard/ps_ast_parser.yml
    private static FrozenSet<string> PsExecutableNames => PsAstParserData.Default.PsExecutableNames;

    private static string? FindPwshPath() {
        var cached = Volatile.Read(ref _cachedPwshPath);
        if (cached is not null) return cached;

        string? found = null;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var separators = new[] { ';' };
        foreach (var dir in pathEnv.Split(separators, StringSplitOptions.RemoveEmptyEntries)) {
            try {
                foreach (var name in new[] { "pwsh.exe", "pwsh" }) {
                    var fullPath = Path.Combine(dir.Trim(), name);
                    if (Path.Exists(fullPath)) {
                        found = fullPath;
                        break;
                    }
                }
            } catch (IOException) { continue; }
            if (found is not null) break;
        }

        if (found is not null) {
            Volatile.Write(ref _cachedPwshPath, found);
        }

        return found;
    }

    private static PsParsedCommand DeserializeParsedCommand(string json, string originalCommand) {
        try {
            var dto = JsonSerializer.Deserialize(json, PsAstJsonContext.Default.PsAstResultDto);
            if (dto is null) {
                return new PsParsedCommand {
                    Valid = false,
                    OriginalCommand = originalCommand,
                    Errors = [new PsParseError { Message = "Failed to deserialize parse output", ErrorId = "DeserializationFailed" }],
                };
            }

            var errors = dto.Errors.Select(e => new PsParseError {
                Message = e.Message,
                ErrorId = e.ErrorId,
            }).ToArray();

            var variables = dto.Variables.Select(v => new PsVariable(v.Path, v.IsSplatted)).ToArray();

            var statements = dto.Statements.Select(DeserializeStatement).ToArray();

            return new PsParsedCommand {
                Valid = dto.Valid,
                OriginalCommand = originalCommand,
                Errors = errors,
                HasStopParsing = dto.HasStopParsing,
                TypeLiterals = [.. dto.TypeLiterals],
                HasUsingStatements = dto.HasUsingStatements,
                HasScriptRequirements = dto.HasScriptRequirements,
                Statements = statements,
                Variables = variables,
            };
        } catch {
            return new PsParsedCommand {
                Valid = false,
                OriginalCommand = originalCommand,
                Errors = [new PsParseError { Message = "Failed to deserialize parse output", ErrorId = "DeserializationFailed" }],
            };
        }
    }

    private static PsStatement DeserializeStatement(PsAstStatementDto s) {
        var commands = s.Elements
            .Select(DeserializeCommandFromElement)
            .Where(c => c is not null)
            .Cast<PsCommandElement>()
            .ToArray();

        var nestedCommands = s.NestedCommands
            .Select(DeserializeCommandFromElement)
            .Where(c => c is not null)
            .Cast<PsCommandElement>()
            .ToArray();

        var redirections = s.Redirections.Select(DeserializeRedirection).ToArray();

        PsSecurityPatterns? securityPatterns = null;
        if (s.SecurityPatterns is { } sp) {
            securityPatterns = new PsSecurityPatterns {
                HasMemberInvocations = sp.HasMemberInvocations,
                HasSubExpressions = sp.HasSubExpressions,
                HasExpandableStrings = sp.HasExpandableStrings,
                HasScriptBlocks = sp.HasScriptBlocks,
            };
        }

        return new PsStatement {
            StatementType = s.Type,
            Commands = commands,
            NestedCommands = nestedCommands,
            Redirections = redirections,
            Text = s.Text,
            SecurityPatterns = securityPatterns,
        };
    }

    private static PsCommandElement? DeserializeCommandFromElement(PsAstElementDto elem) {
        if (elem.Type != "CommandAst") return null;

        if (elem.CommandElements.Count == 0) return null;

        var commandElements = elem.CommandElements
            .Select(c => (c.Text, c.Type, c.Value))
            .ToList();

        var rawName = commandElements[0].Value ?? commandElements[0].Text;
        rawName = StripQuotes(rawName);
        rawName = StripModulePrefix(rawName);

        var nameType = ClassifyCommandName(rawName);
        var name = rawName;

        var args = new List<string>();
        var elementTypes = new List<PsElementType>();

        elementTypes.Add(MapElementTypeFromRaw(commandElements[0].Type));

        for (var i = 1; i < commandElements.Count; i++) {
            args.Add(commandElements[i].Value ?? commandElements[i].Text);
            elementTypes.Add(MapElementTypeFromRaw(commandElements[i].Type));
        }

        var redirections = elem.Redirections.Select(DeserializeRedirection).ToArray();

        return new PsCommandElement {
            Name = name,
            NameType = nameType,
            Args = [.. args],
            ElementTypes = [.. elementTypes],
            Text = elem.Text,
            Redirections = redirections,
        };
    }

    private static PsElementType MapElementTypeFromRaw(string rawType) {
        return rawType switch {
            "ScriptBlockExpressionAst" => PsElementType.ScriptBlock,
            "SubExpressionAst" or "ArrayExpressionAst" or "ParenExpressionAst" => PsElementType.SubExpression,
            "ExpandableStringExpressionAst" => PsElementType.ExpandableString,
            "InvokeMemberExpressionAst" or "MemberExpressionAst" => PsElementType.MemberInvocation,
            "VariableExpressionAst" => PsElementType.Variable,
            "StringConstantExpressionAst" or "ConstantExpressionAst" => PsElementType.StringConstant,
            "CommandParameterAst" => PsElementType.Parameter,
            _ => PsElementType.Other,
        };
    }

    private static PsRedirection DeserializeRedirection(PsAstRedirectionDto r) {
        if (r.Type == "MergingRedirectionAst") {
            return new PsRedirection("2>&1", "", true);
        }

        if (r.Type == "FileRedirectionAst") {
            var op = (r.Append, r.FromStream) switch {
                (true, "Error") => "2>>",
                (true, "All") => "*>>",
                (true, _) => ">>",
                (false, "Error") => "2>",
                (false, "All") => "*>",
                (false, _) => ">",
            };

            return new PsRedirection(op, r.LocationText, false);
        }

        return new PsRedirection(">", "", false);
    }

    private static string StripQuotes(string name) {
        if (name.Length >= 2) {
            var first = name[0];
            var last = name[^1];
            if ((first == '\'' || first == '"') && first == last) {
                return name[1..^1];
            }
        }
        return name;
    }

    private static string StripModulePrefix(string name) {
        var idx = name.LastIndexOf('\\');
        if (idx < 0) return name;

        if (name.Length >= 2 && name[1] == ':') return name;
        if (name.StartsWith("\\\\")) return name;
        if (name.StartsWith(".\\")) return name;
        if (name.StartsWith("..\\")) return name;

        return name[(idx + 1)..];
    }

    private static PsCommandNameType ClassifyCommandName(string name) {
        if (name.Any(c => c > 0x7F)) {
            return PsCommandNameType.Application;
        }

        if (Regex.IsMatch(name, @"^[A-Za-z]+-[A-Za-z][A-Za-z0-9_]*$")) {
            return PsCommandNameType.Cmdlet;
        }

        if (name.Contains('/') || name.Contains('\\') || name.Contains('.')) {
            return PsCommandNameType.Application;
        }

        return PsCommandNameType.Unknown;
    }
}
