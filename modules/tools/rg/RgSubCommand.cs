namespace JoinCode.Rg;

/// <summary>
/// ripgrep 兼容搜索子命令 — jcc rg &lt;pattern&gt; &lt;path2path&gt; [path...]
/// <para>ADR: 0070 — 内置 rg 实现，用 RgEngine（mmap + PLINQ 并行 + 零 GC Span 行遍历）。</para>
/// <para>宽容策略：自动修复 PowerShell 双反斜杠转义、强制路径参数禁止扫盘、超时硬终止。</para>
/// </summary>
internal static class RgSubCommand {
    private static readonly int DefaultTimeoutSeconds = FeatureFlagCatalog.GetInt("RgSubCommand.DefaultTimeoutSeconds"); // yaml默认 30
    private static readonly int MaxTimeoutSeconds = FeatureFlagCatalog.GetInt("RgSubCommand.MaxTimeoutSeconds"); // yaml默认 300

    /// <summary>执行 ripgrep 兼容搜索子命令：解析参数、修复转义、校验路径并调用 RgEngine 输出结果。</summary>
    public static async Task<int?> ExecuteAsync(string[] args, CancellationToken ct) {
        var parsed = ParseArgs(args);
        if (parsed is null) return args.Any(static arg => arg is "-h" or "--help") ? 0 : 2;
        if (parsed.Output.ListFiles) return await ExecuteListFilesAsync(parsed, ct).ConfigureAwait(false);
        if (parsed.Output.TypeList) return ExecuteTypeList();
        var tempFiles = new List<string>();
        try {
            var prepared = await PrepareSearchAsync(parsed, tempFiles, ct).ConfigureAwait(false);
            if (prepared.Query is null) return prepared.ErrorCode;
            return await RunPreparedSearchAsync(prepared.Query, prepared.Pattern, prepared.StdinTempFile, ct).ConfigureAwait(false);
        } finally {
            CleanupTempFiles(tempFiles);
        }
    }

    private static async Task<(RgOptions? Query, string Pattern, string? StdinTempFile, int ErrorCode)> PrepareSearchAsync(
        RgOptions parsed, List<string> tempFiles, CancellationToken ct) {
        var pattern = parsed.Search.Pattern;
        var paths = parsed.Search.Paths;
        if (pattern == "-") {
            if (paths.Any(p => p == "-")) {
                Console.Error.WriteLine("错误: pattern 和 path 不能同时为 '-'（stdin 只能读一次）。");
                return (null, pattern, null, 2);
            }
            pattern = (await Console.In.ReadToEndAsync(ct).ConfigureAwait(false)).TrimEnd('\r', '\n');
            if (string.IsNullOrEmpty(pattern)) {
                Console.Error.WriteLine("错误: 从 stdin 读取的 pattern 为空。");
                return (null, pattern, null, 2);
            }
        }
        string? stdinTempFile = null;
        if (paths.Any(p => p == "-")) {
            var stdinContent = parsed.StdinPathInferred
                ? await RgStreamRunner.ReadInferredStdinAsync(ct).ConfigureAwait(false)
                : (string?)await Console.In.ReadToEndAsync(ct).ConfigureAwait(false);
            if (stdinContent is null) {
                Console.Error.WriteLine($"错误: 没有指定搜索路径，且 {RgStreamRunner.InferredStdinTimeout.TotalSeconds:0} 秒内没有从 stdin 读到内容。");
                Console.Error.WriteLine("      请显式传路径（jcc rg <pattern> <path>），或用 '-' 明确表示从 stdin 读取。");
                return (null, pattern, null, 2);
            }
            if (string.IsNullOrEmpty(stdinContent)) {
                Console.Error.WriteLine("错误: stdin 内容为空。请指定搜索路径，或通过管道提供搜索目标。");
                return (null, pattern, null, 2);
            }
            stdinTempFile = Path.Combine(Path.GetTempPath(), $"jcc-rg-stdin-{Guid.NewGuid():N}.txt").Replace('\\', '/');
            await File.WriteAllTextAsync(stdinTempFile, stdinContent, ct).ConfigureAwait(false);
            tempFiles.Add(stdinTempFile);
            paths = paths.Select(p => p == "-" ? stdinTempFile : p).ToList();
            parsed = parsed with { Search = parsed.Search with { Paths = paths } };
        }
        var fixedPattern = FixPowerShellEscaping(pattern);
        if (!ReferenceEquals(fixedPattern, pattern)) {
            Console.Error.WriteLine($"提示: 已自动修复 PowerShell 双反斜杠转义: \"{pattern}\" → \"{fixedPattern}\"");
        }
        pattern = fixedPattern;
        if (string.IsNullOrEmpty(pattern)) {
            Console.Error.WriteLine("错误: pattern 为空");
            return (null, pattern, stdinTempFile, 2);
        }
        if (!ValidatePaths(paths)) return (null, pattern, stdinTempFile, 2);
        return (parsed, pattern, stdinTempFile, 0);
    }

    private static async Task<int> RunPreparedSearchAsync(RgOptions parsed, string pattern, string? stdinTempFile, CancellationToken ct) {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(parsed.Output.TimeoutSeconds));
        var token = timeoutCts.Token;
        try {
            var query = BuildQuery(parsed, pattern, parsed.Search.Paths);
            ReportStreamFallback(parsed);
            if (RgStreamRunner.CanStream(parsed)) {
                return await Task.Run(() => RgStreamRunner.StreamSearch(query, parsed, token), token).ConfigureAwait(false);
            }
            RgOutcome outcome;
            try {
                outcome = await Task.Run(() => RgEngine.Search(query, token), token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                Console.Error.WriteLine($"搜索超时（{parsed.Output.TimeoutSeconds}s）。请缩小搜索范围、用 --type/-g 过滤，或增加 --timeout。");
                return 124;
            }
            return RgOutputWriter.OutputOutcome(outcome, parsed, stdinTempFile);
        } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
            Console.Error.WriteLine($"搜索超时（{parsed.Output.TimeoutSeconds}s）— 已硬终止。");
            return 124;
        }
    }

    private static void ReportStreamFallback(RgOptions parsed) {
        if (!parsed.Output.Stream || RgStreamRunner.CanStream(parsed)) return;
        var reasons = new List<string>();
        if (parsed.Output.Json) reasons.Add("--json");
        if (parsed.Output.ListFiles) reasons.Add("--files");
        if (!string.IsNullOrEmpty(parsed.Output.Sort) && parsed.Output.Sort != "none") reasons.Add($"--sort {parsed.Output.Sort}");
        if (parsed.Output.Offset.HasValue && parsed.Output.Offset.Value > 0) reasons.Add($"--offset {parsed.Output.Offset}");
        if (reasons.Count > 0) Console.Error.WriteLine($"提示: --stream 与 {string.Join(", ", reasons)} 不兼容，已回退全量模式。");
    }

    private static void CleanupTempFiles(List<string> tempFiles) {
        foreach (var f in tempFiles) {
            try { if (File.Exists(f)) File.Delete(f); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[RgSubCommand] 清理临时文件失败: {f} - {ex.Message}"); }
        }
    }

    /// <summary>
    /// 执行 --type-list — 列出所有内置文件类型及其 glob 模式（对齐 ripgrep --type-list 格式）。
    /// </summary>
    private static int ExecuteTypeList() {
        foreach (var (type, exts) in FileTypeExtensionMap.Map.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)) {
            var globs = exts.Select(e => e.StartsWith('.') ? $"*{e}" : e);
            Console.WriteLine($"{type}: {string.Join(", ", globs)}");
        }
        return 0;
    }

    /// <summary>
    /// 执行 --files 列文件模式 — 校验路径（防扫盘约束不放松）后复用 RgEngine.ListFiles 过滤链（gitignore/glob/type/二进制排除）。
    /// </summary>
    private static async Task<int?> ExecuteListFilesAsync(RgOptions opts, CancellationToken ct) {
        if (!ValidatePaths(opts.Search.Paths))
            return 2;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(opts.Output.TimeoutSeconds));
        var token = timeoutCts.Token;

        try {
            var query = BuildQuery(opts, pattern: "");
            RgOutcome outcome;
            try {
                outcome = await Task.Run(() => RgEngine.ListFiles(query, token), token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                Console.Error.WriteLine($"列文件超时（{opts.Output.TimeoutSeconds}s）。请缩小范围、用 --type/-g 过滤，或增加 --timeout。");
                return 124;
            }

            return RgOutputWriter.OutputOutcome(outcome, opts);
        } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
            Console.Error.WriteLine($"列文件超时（{opts.Output.TimeoutSeconds}s）— 已硬终止。");
            return 124;
        }
    }

    /// <summary>从解析结果构造 RgOptions（搜索与列文件模式共用）。</summary>
    private static RgQuery BuildQuery(RgOptions parsed, string? pattern, IReadOnlyList<string>? paths = null) =>
        new(parsed.Search with { Pattern = pattern ?? "", Paths = paths ?? parsed.Search.Paths }, parsed.Output);

    /// <summary>校验路径安全与存在性（搜索与列文件共用，防扫盘约束不放松）。</summary>
    private static bool ValidatePaths(IReadOnlyList<string> paths) {
        foreach (var p in paths) {
            if (IsRootOrUnsafePath(p)) {
                Console.Error.WriteLine($"拒绝在根目录或无效路径上扫盘: {p}。请指定具体子目录（如 . 或 src/）。");
                return false;
            }
            if (!File.Exists(p) && !Directory.Exists(p)) {
                Console.Error.WriteLine($"路径不存在: {p}");
                return false;
            }
        }
        return true;
    }

    internal static RgOptions? ParseArgs(string[] args) {
        var ctx = new RgParseContext();
        if (!ParseArgTokens(args, ctx)) {
            return null;
        }
        if (!ResolvePatternAndPaths(ctx)) {
            return null;
        }
        return BuildRgOptions(ctx);
    }

    private sealed class RgParseContext {
        public string? Pattern;
        public List<string> Paths = [];
        public RgParseState State = new();
        public long? MaxFilesize;
        public bool ListFiles;
        public bool TypeList;
        public bool FormatExplicitlySet;
        public bool Stream;
        // 这个 "-" 不是用户写的，是下面「没有路径就猜 stdin」补上的。
        // 猜出来的就必须有上限：否则 stdin 是「打开但永不 EOF」的管道时会静默挂死。
        public bool StdinPathInferred;
    }

    private static bool ParseArgTokens(string[] args, RgParseContext ctx) {
        for (var i = 1; i < args.Length; i++) {
            var arg = args[i];
            if (arg.Length == 0)
                continue;
            if (arg == "-") {
                HandleDashToken(ctx);
                continue;
            }
            if (arg[0] != '-') {
                HandlePositionalToken(ctx, arg);
                continue;
            }
            if (arg == "--help" || arg == "-h") {
                PrintUsage();
                return false;
            }
            if (arg.StartsWith("--")) {
                if (!HandleLongOption(args, ref i, arg, ctx)) return false;
            } else if (!ParseShortOptionCluster(arg, args, ref i, ctx.State)) {
                return false;
            }
        }
        return true;
    }

    private static void HandleDashToken(RgParseContext ctx) {
        if (ctx.Pattern is null && ctx.State.RegexpPatterns.Count == 0)
            ctx.Pattern = "-";
        else
            ctx.Paths.Add("-");
    }

    private static void HandlePositionalToken(RgParseContext ctx, string arg) {
        if (ctx.Pattern is not null && ctx.Paths.Count > 0) {
            switch (arg) {
                case "content": ctx.State.OutputMode = SearchOutputMode.Content; return;
                case "count": ctx.State.OutputMode = SearchOutputMode.Count; return;
                case "files-with-matches": ctx.State.OutputMode = SearchOutputMode.Files; return;
                case "json": ctx.State.Json = true; return;
                case "hidden": ctx.State.Hidden = true; return;
                case "no-ignore": ctx.State.NoIgnore = true; return;
            }
        }
        if (ctx.Pattern is null && ctx.State.RegexpPatterns.Count == 0)
            ctx.Pattern = arg;
        else
            ctx.Paths.Add(arg);
    }

    private static bool HandleLongOption(string[] args, ref int i, string arg, RgParseContext ctx) {
        var eqIdx = arg.IndexOf('=');
        var name = eqIdx > 0 ? arg[..eqIdx] : arg;
        var inlineValue = eqIdx > 0 ? arg[(eqIdx + 1)..] : null;
        if (TryApplyLongBooleanOption(name, ctx)) return true;
        if (TryApplyLongValueOption(args, ref i, name, inlineValue, ctx)) return true;
        Console.Error.WriteLine($"未知选项: {name}（用 jcc rg --help 查看可用选项）");
        return false;
    }

    private static bool TryApplyLongBooleanOption(string name, RgParseContext ctx) {
        var state = ctx.State;
        switch (name) {
            case "--ignore-case": state.CaseInsensitive = true; return true;
            case "--smart-case": state.SmartCase = true; return true;
            case "--word-regexp": state.WordRegexp = true; return true;
            case "--only-matching": state.OnlyMatching = true; return true;
            case "--line-number": state.LineNumbers = true; return true;
            case "--no-line-number": state.LineNumbers = false; return true;
            case "--multiline":
            case "--multiline-dotall": state.Multiline = true; return true;
            case "--fixed-strings": state.FixedStrings = true; return true;
            case "--hidden": state.Hidden = true; return true;
            case "--no-ignore": state.NoIgnore = true; return true;
            case "--json": state.Json = true; return true;
            case "--stream": ctx.Stream = true; return true;
            case "--files": ctx.ListFiles = true; state.OutputMode = SearchOutputMode.Files; return true;
            case "--type-list": ctx.TypeList = true; return true;
            case "--heading":
            case "--no-heading":
            case "--null":
            case "--pretty":
            case "--with-filename":
            case "--no-filename":
            case "--text":
            case "--stats":
            case "--column":
            case "--crlf":
            case "--debug":
            case "--trace":
            case "--follow":
            case "--search-zip":
            case "--pcre2": return true;
            default: return false;
        }
    }

    private static bool TryApplyLongValueOption(string[] args, ref int i, string name, string? inlineValue, RgParseContext ctx) {
        var state = ctx.State;
        switch (name) {
            case "--format": {
                var v = inlineValue ?? ReadNextValue(args, ref i);
                if (string.Equals(v, "json", StringComparison.OrdinalIgnoreCase))
                    state.Json = true;
                else if (string.Equals(v, "text", StringComparison.OrdinalIgnoreCase))
                    state.Json = false;
                ctx.FormatExplicitlySet = true;
                return true;
            }
            case "--count":
            case "--count-matches": state.OutputMode = SearchOutputMode.Count; return true;
            case "--files-with-matches": state.OutputMode = SearchOutputMode.Files; return true;
            case "--content": state.OutputMode = SearchOutputMode.Content; return true;
            case "--invert-match": state.InvertMatch = true; return true;
            case "--line-regexp": state.LineRegexp = true; return true;
            case "--unrestricted": state.Hidden = true; state.NoIgnore = true; return true;
            case "--file":
            case "--regex-file": {
                var filePath = inlineValue ?? ReadNextValue(args, ref i);
                if (filePath is not null && File.Exists(filePath))
                    ctx.Pattern = File.ReadAllText(filePath).TrimEnd('\r', '\n');
                return true;
            }
            case "--regexp": { var v = inlineValue ?? ReadNextValue(args, ref i); if (v is not null) state.RegexpPatterns.Add(v); return true; }
            case "--glob":
            case "--include": { var v = inlineValue ?? ReadNextValue(args, ref i); if (v is not null) state.Globs.Add(v); return true; }
            case "--exclude": { var v = inlineValue ?? ReadNextValue(args, ref i); if (v is not null) state.Globs.Add($"!{v}"); return true; }
            case "--max-count": state.MaxCount = ParseInt(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--threads": state.Threads = ParseInt(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--max-filesize": ctx.MaxFilesize = ParseFileSize(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--replace": state.Replace = inlineValue ?? ReadNextValue(args, ref i); return true;
            case "--sort": state.Sort = inlineValue ?? ReadNextValue(args, ref i); return true;
            case "--sortr": state.Sort = "r" + (inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--type": state.FileType = inlineValue ?? ReadNextValue(args, ref i); return true;
            case "--type-not": state.TypeNot = inlineValue ?? ReadNextValue(args, ref i); return true;
            case "--head-limit": state.HeadLimit = ParseInt(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--offset": state.Offset = ParseInt(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--timeout": state.TimeoutSeconds = ClampTimeout(ParseInt(inlineValue ?? ReadNextValue(args, ref i))); return true;
            case "--before-context": state.Before = ParseInt(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--after-context": state.After = ParseInt(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--context": state.Context = ParseInt(inlineValue ?? ReadNextValue(args, ref i)); return true;
            case "--color":
            case "--type-add":
            case "--ignore-file":
            case "--max-depth":
            case "--max-columns":
            case "--path-separator":
            case "--encoding":
                _ = inlineValue ?? ReadNextValue(args, ref i); return true;
            default: return false;
        }
    }

    private static bool ResolvePatternAndPaths(RgParseContext ctx) {
        var state = ctx.State;
        if (ctx.ListFiles) {
            // --files 无 pattern 概念:已收集的位置参数(含 --files 出现在位置参数之后的场景)统一归入 paths
            if (ctx.Pattern is not null && ctx.Pattern != "-") {
                ctx.Paths = [ctx.Pattern, .. ctx.Paths];
                ctx.Pattern = null;
            }
        } else if (state.RegexpPatterns.Count > 0) {
            if (ctx.Pattern is not null)
                ctx.Paths.Add(ctx.Pattern);
            ctx.Pattern = string.Join("|", state.RegexpPatterns);
        }
        if (state.LineRegexp && ctx.Pattern is not null)
            ctx.Pattern = $"^(?:{ctx.Pattern})$";
        if (ctx.Pattern is null && !ctx.ListFiles && !ctx.TypeList) {
            Console.Error.WriteLine("错误: 缺少 pattern 参数。用法: jcc rg <pattern> <path> [path...] 或 jcc rg --files <path>");
            PrintUsage();
            return false;
        }
        if (ctx.Paths.Count == 0 && !ctx.TypeList) {
            // 宽容：stdin 被重定向/管道时，自动从 stdin 读取搜索目标
            // --files 模式不从 stdin 读取（列文件模式无 stdin 概念）
            if (!ctx.ListFiles && Console.IsInputRedirected) {
                ctx.Paths.Add("-");
                ctx.StdinPathInferred = true;
            } else {
                Console.Error.WriteLine("错误: 必须指定搜索路径。禁止无路径搜索（会扫盘卡死）。");
                Console.Error.WriteLine("用法: jcc rg <pattern> <path> [path...]");
                Console.Error.WriteLine("示例: jcc rg \"WorktreeToolNameEnumConstants\" core/ --type cs -l");
                Console.Error.WriteLine("      jcc rg \"class SearchService\" app/JoinCode -n --content");
                return false;
            }
        }
        return true;
    }

    private static RgOptions BuildRgOptions(RgParseContext ctx) {
        var state = ctx.State;
        if (!ctx.FormatExplicitlySet) {
            var envFormat = Environment.GetEnvironmentVariable(JccEnvVar.OutputFormat.ToValue());
            if (string.Equals(envFormat, "json", StringComparison.OrdinalIgnoreCase))
                state.Json = true;
            else if (string.Equals(envFormat, "text", StringComparison.OrdinalIgnoreCase))
                state.Json = false;
        }
        var effectiveLineNumbers = state.LineNumbers || state.OutputMode == SearchOutputMode.Content;
        return new RgOptions(
            new RgSearchSpec(
                Pattern: ctx.Pattern ?? "",
                Paths: ctx.Paths,
                Globs: state.Globs,
                FileType: state.FileType,
                TypeNot: state.TypeNot,
                CaseInsensitive: state.CaseInsensitive,
                SmartCase: state.SmartCase,
                WordRegexp: state.WordRegexp,
                OnlyMatching: state.OnlyMatching,
                Replace: state.Replace,
                Multiline: state.Multiline,
                FixedStrings: state.FixedStrings,
                Hidden: state.Hidden,
                NoIgnore: state.NoIgnore,
                InvertMatch: state.InvertMatch,
                LineRegexp: state.LineRegexp),
            new RgOutputSpec(
                Json: state.Json,
                LineNumbers: effectiveLineNumbers,
                Before: state.Before,
                After: state.After,
                Context: state.Context,
                HeadLimit: state.HeadLimit,
                Offset: state.Offset,
                TimeoutSeconds: state.TimeoutSeconds,
                OutputMode: state.OutputMode,
                Sort: state.Sort,
                MaxCount: state.MaxCount,
                Threads: state.Threads,
                MaxFilesize: ctx.MaxFilesize,
                ListFiles: ctx.ListFiles,
                TypeList: ctx.TypeList,
                Stream: ctx.Stream),
            StdinPathInferred: ctx.StdinPathInferred);
    }

    private static string? ReadNextValue(string[] args, ref int i) {
        if (i + 1 < args.Length && !args[i + 1].StartsWith('-')) {
            i++;
            return args[i];
        }
        return null;
    }

    private static int ParseInt(string? value) {
        if (int.TryParse(value, out var n))
            return n;
        Console.Error.WriteLine($"警告: 数值参数 '{value}' 不是有效整数，按 0 处理");
        return 0;
    }

    private static long? ParseFileSize(string? value) {
        if (string.IsNullOrEmpty(value))
            return null;
        var span = value.AsSpan();
        var last = span[^1];
        var multiplier = last switch {
            'K' or 'k' => 1024L,
            'M' or 'm' => 1024L * 1024,
            'G' or 'g' => 1024L * 1024 * 1024,
            _ => 1L,
        };
        var numLen = multiplier == 1 ? span.Length : span.Length - 1;
        if (long.TryParse(span[..numLen], out var n))
            return n * multiplier;
        Console.Error.WriteLine($"警告: 文件大小参数 '{value}' 不是有效数值，按 0 处理");
        return 0;
    }

    private static int ClampTimeout(int seconds) {
        if (seconds <= 0)
            return DefaultTimeoutSeconds;
        return Math.Min(seconds, MaxTimeoutSeconds);
    }

    private static bool ParseShortOptionCluster(string arg, string[] args, ref int i, RgParseState state) {
        var span = arg.AsSpan(1);
        var j = 0;
        while (j < span.Length) {
            var c = span[j];
            switch (c) {
                case 'i': state.CaseInsensitive = true; j++; break;
                case 'S': state.SmartCase = true; j++; break;
                case 'w': state.WordRegexp = true; j++; break;
                case 'o': state.OnlyMatching = true; j++; break;
                case 'n': state.LineNumbers = true; j++; break;
                case 'U': state.Multiline = true; j++; break;
                case 'F': state.FixedStrings = true; j++; break;
                case 'c': state.OutputMode = SearchOutputMode.Count; j++; break;
                case 'l': state.OutputMode = SearchOutputMode.Files; j++; break;
                case 'v': state.InvertMatch = true; j++; break;
                case 'x': state.LineRegexp = true; j++; break;
                case 'm': state.MaxCount = ParseInt(ConsumeShortString(span, ref j, args, ref i)); break;
                case 'e': { var v = ConsumeShortString(span, ref j, args, ref i); if (v is not null) state.RegexpPatterns.Add(v); } break;
                case 'j': state.Threads = ParseInt(ConsumeShortString(span, ref j, args, ref i)); break;
                case 'A': state.After = ConsumeShortNumber(span, ref j, args, ref i); break;
                case 'B': state.Before = ConsumeShortNumber(span, ref j, args, ref i); break;
                case 'C': state.Context = ConsumeShortNumber(span, ref j, args, ref i); break;
                case 'g': { var v = ConsumeShortString(span, ref j, args, ref i); if (v is not null) state.Globs.Add(v); } break;
                case 't': state.FileType = ConsumeShortString(span, ref j, args, ref i); break;
                case 'T': state.TypeNot = ConsumeShortString(span, ref j, args, ref i); break;
                case 'r': state.Replace = ConsumeShortString(span, ref j, args, ref i); break;
                case 'h': PrintUsage(); return false;
                case '0': j++; break;
                case 'a': j++; break;
                case 'u': state.Hidden = true; state.NoIgnore = true; j++; break;
                case 'L': j++; break;
                case 'z': j++; break;
                case 'P': j++; break;
                case 'E': _ = ConsumeShortString(span, ref j, args, ref i); break;
                case 'f': {
                    var filePath = ConsumeShortString(span, ref j, args, ref i);
                    if (filePath is not null && File.Exists(filePath))
                        foreach (var line in File.ReadAllLines(filePath))
                            if (!string.IsNullOrEmpty(line))
                                state.RegexpPatterns.Add(line);
                } break;
                case 'D': _ = ConsumeShortString(span, ref j, args, ref i); break;
                default:
                Console.Error.WriteLine($"未知短参数: -{c}（在 {arg} 中）");
                return false;
            }
        }
        return true;
    }

    private static int? ConsumeShortNumber(ReadOnlySpan<char> span, ref int j, string[] args, ref int i) {
        j++;
        if (j < span.Length) {
            var rest = span[j..];
            if (int.TryParse(rest, out var n)) {
                j = span.Length;
                return n;
            }
        }
        var next = ReadNextValue(args, ref i);
        j = span.Length;
        return ParseInt(next);
    }

    private static string? ConsumeShortString(ReadOnlySpan<char> span, ref int j, string[] args, ref int i) {
        j++;
        if (j < span.Length) {
            var rest = span[j..].ToString();
            j = span.Length;
            return rest;
        }
        var next = ReadNextValue(args, ref i);
        j = span.Length;
        return next;
    }

    internal static string FixPowerShellEscaping(string pattern) {
        if (pattern.Length < 2 || !pattern.Contains('\\'))
            return pattern;

        var sb = new StringBuilder(pattern.Length);
        var span = pattern.AsSpan();
        var modified = false;
        for (var i = 0; i < span.Length; i++) {
            if (span[i] == '\\' && i + 2 < span.Length && span[i + 1] == '\\' && IsRegexMetaChar(span[i + 2])) {
                sb.Append('\\');
                sb.Append(span[i + 2]);
                i += 2;
                modified = true;
            } else {
                sb.Append(span[i]);
            }
        }
        return modified ? sb.ToString() : pattern;
    }

    internal static bool IsRegexMetaChar(char c)
        => c is 's' or 'S' or 'd' or 'D' or 'w' or 'W' or 'b' or 'B'
            or '{' or '}' or '[' or ']' or '(' or ')' or '.' or '+' or '*' or '?'
            or '|' or '^' or '$' or 'n' or 'r' or 't' or 'f' or 'v' or '0' or 'x' or 'u' or 'c' or 'p' or 'P' or 'k' or 'A' or 'Z' or 'z' or 'G';

    internal static bool IsRootPath(string fullPath) => PathSafetyValidator.IsRootPath(fullPath);

    private static bool IsRootOrUnsafePath(string? path) => PathSafetyValidator.IsRootOrUnsafePath(path);








    private static void PrintUsage() {
        Console.WriteLine("jcc rg <pattern> <path> [path...] — ripgrep 兼容搜索（mmap +AOT + PLINQ 并行 + 零 GC）");
        Console.WriteLine();
        Console.WriteLine("""
            用法示例:
              jcc rg "finally\s*\{" core/ --type cs -g "!**/tests/**"
              jcc rg "TODO|FIXME" src/ -i -n -C 2
              jcc rg "class\s+\w+Service" app/JoinCode -A 2 -B 1 --content
              jcc rg "public" modules/ --stream | head -1            # 流式输出，首行立即到达
              echo "TODO" | jcc rg - modules/abstractions --type cs    # stdin 作为 pattern
              git diff | jcc rg "TODO" -                                # stdin 作为搜索内容（对齐 rg -）

            --stream 流式输出:
              搜索到结果立即输出到 stdout，不等全量搜索完成
              适用于管道场景（| head / | grep），首行立即到达
              输出顺序不确定（先完成的文件先输出），与 ripgrep 并行搜索一致
              限制: 不能与 --json/--sort/--head-limit/--offset 同用（需全量排序/分页）

            stdin 支持（- 占位符）:
              - 作为 pattern（第一个位置参数）: 从 stdin 读取搜索词
              - 作为 path（后续位置参数）: 从 stdin 读取要搜索的内容，写入临时文件
              - 两者不能同时为 '-'（stdin 只能读一次）
              - 不写 path 且 stdin 被重定向时自动按 '-' 处理，但最多等 3 秒没数据就报错（避免挂死）
                显式写 '-' 时不设上限，慢管道（git diff 之类）也能等完

            常用选项:
              -r, --replace <文本>      把匹配替换成该文本（注意不是「递归」：给了 path 就递归）
              -c, --count               每文件只输出匹配数
              -l, --files-with-matches  只列有匹配的文件名
              -i / -F / -n / -C N       忽略大小写 / 固定字符串 / 行号 / 上下文 N 行

            宽容策略:
              1. PowerShell 把 \s 传成 \\s → 自动修复为 \s
              2. 缺少 path → stdin 被重定向时按 '-' 读（限 3 秒）；否则立即报错退出（禁止无路径扫盘）
              3. 根目录（C:\ / /）→ 拒绝扫盘
              4. 超时 → 硬终止返回退出码 124
              5. 无匹配 → 退出码 1（对齐 rg）
              6. 二进制文件自动跳过，遵守 .gitignore
              7. mmap 零拷贝读取大文件（>64KB），PLINQ 并行，Span 零 GC 行遍历

            退出码:
              0 = 有匹配
              1 = 无匹配（与 ripgrep 一致）
              2 = 参数/用法错误（路径非法、pattern 与 path 同时为 '-' 等）
              124 = 搜索超时（已硬终止）
            """);
    }

}

