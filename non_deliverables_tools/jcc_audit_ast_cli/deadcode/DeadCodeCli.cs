namespace JccAuditCli;

/// <summary>
/// deadcode 子命令退出码。
/// </summary>
internal static class DeadCodeExitCodes {
    /// <summary>分析完成且未命中 --fail-on。</summary>
    public const int Ok = 0;
    /// <summary>内部错误。</summary>
    public const int InternalError = 1;
    /// <summary>命中 --fail-on 判据。</summary>
    public const int Findings = 2;
    /// <summary>子命令尚未实现。</summary>
    public const int NotImplemented = 3;
    /// <summary>用法错误。</summary>
    public const int UsageError = 64;
}

/// <summary>
/// deadcode 子命令解析后的选项。
/// </summary>
internal sealed record DeadCodeOptions {
    /// <summary>获取子命令（audit / analyze / explain）。</summary>
    public string Command { get; init; } = string.Empty;
    /// <summary>获取目标路径。</summary>
    public string Path { get; init; } = string.Empty;
    /// <summary>获取 explain 的目标符号。</summary>
    public string? Symbol { get; init; }
    /// <summary>获取根清单 YAML 路径。</summary>
    public string? Roots { get; init; }
    /// <summary>获取分析范围子目录。</summary>
    public string? Scope { get; init; }
    /// <summary>获取输出格式（json / text）。</summary>
    public string Format { get; init; } = "json";
    /// <summary>获取完整报告输出路径。</summary>
    public string? Output { get; init; }
    /// <summary>获取判定策略（none / dead / new）。</summary>
    public string FailOn { get; init; } = "none";
    /// <summary>获取 SIMD 开关（auto / off）。</summary>
    public string Simd { get; init; } = "auto";
    /// <summary>获取并行度。</summary>
    public int Jobs { get; init; } = Environment.ProcessorCount;
    /// <summary>获取基线文件路径。</summary>
    public string? Baseline { get; init; }
}

/// <summary>
/// 选项解析状态。
/// </summary>
internal enum DeadCodeParseStatus {
    /// <summary>解析成功。</summary>
    Ok,
    /// <summary>请求帮助。</summary>
    Help,
    /// <summary>用法错误。</summary>
    UsageError,
}

/// <summary>
/// 选项解析结果。
/// </summary>
/// <param name="Status">解析状态。</param>
/// <param name="Options">解析出的选项（成功时非空）。</param>
/// <param name="Message">错误信息或帮助对应的子命令。</param>
internal sealed record DeadCodeParseOutcome(DeadCodeParseStatus Status, DeadCodeOptions? Options = null, string? Message = null);

/// <summary>
/// deadcode 参数解析中间态。
/// </summary>
internal sealed record DeadCodeRawOptions {
    /// <summary>获取或设置 --path 值。</summary>
    public string? Path { get; set; }
    /// <summary>获取或设置 --roots 值。</summary>
    public string? Roots { get; set; }
    /// <summary>获取或设置 --scope 值。</summary>
    public string? Scope { get; set; }
    /// <summary>获取或设置 --format 值。</summary>
    public string? Format { get; set; }
    /// <summary>获取或设置 --output 值。</summary>
    public string? Output { get; set; }
    /// <summary>获取或设置 --fail-on 值。</summary>
    public string? FailOn { get; set; }
    /// <summary>获取或设置 --simd 值。</summary>
    public string? Simd { get; set; }
    /// <summary>获取或设置 --jobs 值。</summary>
    public int? Jobs { get; set; }
    /// <summary>获取或设置 --baseline 值。</summary>
    public string? Baseline { get; set; }
    /// <summary>获取位置参数列表。</summary>
    public List<string> Positionals { get; } = [];
}

/// <summary>
/// deadcode 子命令参数解析器。
/// </summary>
internal static class DeadCodeOptionsParser {
    private static readonly string[] CommandNames = ["audit", "analyze", "explain"];

    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal) {
        "--path", "--roots", "--scope", "--format", "--output", "--fail-on", "--simd", "--jobs", "--baseline",
    };

    /// <summary>
    /// 解析 deadcode 参数。
    /// </summary>
    /// <param name="args">deadcode 之后的参数。</param>
    /// <returns>解析结果。</returns>
    public static DeadCodeParseOutcome Parse(string[] args) {
        if (args.Length == 0) return Error("缺少子命令（audit | analyze | explain）");
        if (args[0] is "-h" or "--help") return new DeadCodeParseOutcome(DeadCodeParseStatus.Help);
        var command = args[0];
        if (Array.IndexOf(CommandNames, command) < 0) return Error($"未知子命令: {command}");
        if (args.Contains("-h", StringComparer.Ordinal) || args.Contains("--help", StringComparer.Ordinal)) {
            return new DeadCodeParseOutcome(DeadCodeParseStatus.Help, Message: command);
        }

        var (raw, parseError) = ParseRawOptions(args);
        if (raw is null) return Error(parseError ?? "参数解析失败");
        return BuildOutcome(command, raw);
    }

    private static (DeadCodeRawOptions? Raw, string? Error) ParseRawOptions(string[] args) {
        var raw = new DeadCodeRawOptions();
        for (var i = 1; i < args.Length; i++) {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal)) {
                raw.Positionals.Add(arg);
                continue;
            }
            if (!ValueOptions.Contains(arg)) return (null, $"未知选项: {arg}");
            if (i + 1 >= args.Length) return (null, $"选项 {arg} 缺少参数值");
            var error = ApplyOption(raw, arg, args[++i]);
            if (error is not null) return (null, error);
        }
        return (raw, null);
    }

    private static string? ApplyOption(DeadCodeRawOptions raw, string option, string value) {
        switch (option) {
            case "--path": raw.Path = value; return null;
            case "--roots": raw.Roots = value; return null;
            case "--scope": raw.Scope = value; return null;
            case "--format": raw.Format = value; return null;
            case "--output": raw.Output = value; return null;
            case "--fail-on": raw.FailOn = value; return null;
            case "--simd": raw.Simd = value; return null;
            case "--baseline": raw.Baseline = value; return null;
            case "--jobs":
                if (!int.TryParse(value, out var jobs) || jobs <= 0) return $"--jobs 必须是正整数，收到: {value}";
                raw.Jobs = jobs;
                return null;
            default:
                return $"未知选项: {option}";
        }
    }

    private static DeadCodeParseOutcome BuildOutcome(string command, DeadCodeRawOptions raw) {
        if (command == "explain") return BuildExplainOutcome(raw);
        var pathError = ResolveTargetPath(raw, out var path);
        if (pathError is not null) return Error(pathError);
        return CreateOutcome(command, path, symbol: null, raw);
    }

    private static DeadCodeParseOutcome BuildExplainOutcome(DeadCodeRawOptions raw) {
        if (raw.Positionals.Count > 1) return Error("explain 只接受一个符号位置参数");
        if (string.IsNullOrWhiteSpace(raw.Path)) return Error("explain 需要 --path <path>");
        if (raw.Positionals.Count == 0) return Error("explain 需要 <symbol> 位置参数");
        if (string.IsNullOrWhiteSpace(raw.Positionals[0])) return Error("explain 需要 <symbol> 位置参数");
        return CreateOutcome("explain", raw.Path, raw.Positionals[0], raw);
    }

    private static string? ResolveTargetPath(DeadCodeRawOptions raw, out string path) {
        path = string.Empty;
        if (raw.Positionals.Count > 1) return "只接受一个目标路径位置参数";
        if (raw.Positionals.Count == 1) {
            if (!string.IsNullOrWhiteSpace(raw.Path)) return "路径重复：位置参数与 --path 只能给一个";
            path = raw.Positionals[0];
            return null;
        }
        if (string.IsNullOrWhiteSpace(raw.Path)) return "需要目标路径（位置参数或 --path）";
        path = raw.Path;
        return null;
    }

    private static DeadCodeParseOutcome CreateOutcome(string command, string? path, string? symbol, DeadCodeRawOptions raw) {
        if (string.IsNullOrWhiteSpace(path)) return Error("需要目标路径（位置参数或 --path）");
        if (raw.Format is not null and not ("json" or "text")) return Error($"--format 只支持 json|text，收到: {raw.Format}");
        if (raw.FailOn is not null and not ("none" or "dead" or "new")) return Error($"--fail-on 只支持 none|dead|new，收到: {raw.FailOn}");
        if (raw.Simd is not null and not ("auto" or "off")) return Error($"--simd 只支持 auto|off，收到: {raw.Simd}");
        var options = new DeadCodeOptions {
            Command = command,
            Path = path,
            Symbol = symbol,
            Roots = raw.Roots,
            Scope = raw.Scope,
            Format = raw.Format ?? "json",
            Output = raw.Output,
            FailOn = raw.FailOn ?? "none",
            Simd = raw.Simd ?? "auto",
            Jobs = raw.Jobs ?? Environment.ProcessorCount,
            Baseline = raw.Baseline,
        };
        return new DeadCodeParseOutcome(DeadCodeParseStatus.Ok, options);
    }

    private static DeadCodeParseOutcome Error(string message) =>
        new(DeadCodeParseStatus.UsageError, Message: message);
}

/// <summary>
/// deadcode 子命令入口（Program.RunDeadCodeCommand 的实现宿主）。
/// </summary>
internal static class DeadCodeCli {
    /// <summary>
    /// 执行 deadcode 子命令。
    /// </summary>
    /// <param name="args">deadcode 之后的参数。</param>
    /// <returns>进程退出码。</returns>
    public static async Task<int> RunAsync(string[] args) {
        var outcome = DeadCodeOptionsParser.Parse(args);
        if (outcome.Status == DeadCodeParseStatus.Help) {
            PrintDeadCodeUsage(outcome.Message, toError: false);
            return DeadCodeExitCodes.Ok;
        }
        if (outcome.Status == DeadCodeParseStatus.UsageError) {
            Console.Error.WriteLine($"deadcode: {outcome.Message}");
            PrintDeadCodeUsage(outcome.Message, toError: true);
            return DeadCodeExitCodes.UsageError;
        }

        var options = outcome.Options;
        if (options is null) {
            Console.Error.WriteLine("deadcode: 内部参数解析错误");
            return DeadCodeExitCodes.InternalError;
        }
        if (!File.Exists(options.Path) && !Directory.Exists(options.Path)) {
            Console.Error.WriteLine($"deadcode: 路径不存在: {options.Path}");
            return DeadCodeExitCodes.UsageError;
        }

        return await DeadCodeRunner.ExecuteAsync(options).ConfigureAwait(false);
    }

    private static void PrintDeadCodeUsage(string? command, bool toError) {
        var writer = toError ? Console.Error : Console.Out;
        writer.WriteLine("jcc-audit deadcode - 死代码/可达性审计（只读，不删除代码）");
        writer.WriteLine();
        if (!string.IsNullOrEmpty(command) && Array.IndexOf(["audit", "analyze", "explain"], command) >= 0) {
            WriteCommandUsage(writer, command);
            return;
        }
        writer.WriteLine("用法: jcc-audit deadcode <command> <path> [选项]");
        writer.WriteLine();
        writer.WriteLine("子命令:");
        writer.WriteLine("  audit <path>          全仓跨项目可达性审计（slnx / csproj / 目录；三态报告）");
        writer.WriteLine("  analyze <path>        单编译符号级死代码扫描（csproj / 目录）");
        writer.WriteLine("  explain <symbol>      解释符号为什么活/为什么死（需 --path）");
        writer.WriteLine();
        WriteCommonOptions(writer);
        writer.WriteLine("  -h, --help            显示帮助");
        writer.WriteLine();
        WriteExitCodes(writer);
    }

    private static void WriteCommandUsage(TextWriter writer, string command) {
        switch (command) {
            case "audit":
                writer.WriteLine("用法: jcc-audit deadcode audit <path> [选项]");
                writer.WriteLine();
                writer.WriteLine("全仓跨项目可达性审计：输出 dead / test-only / uncertain 三态报告。");
                writer.WriteLine("path 支持 .slnx / .csproj / 目录。");
                break;
            case "analyze":
                writer.WriteLine("用法: jcc-audit deadcode analyze <path> [选项]");
                writer.WriteLine();
                writer.WriteLine("单编译内符号级死代码扫描；path 支持 .csproj / 目录。");
                break;
            case "explain":
                writer.WriteLine("用法: jcc-audit deadcode explain <symbol> --path <path> [选项]");
                writer.WriteLine();
                writer.WriteLine("解释单个符号的保护根或到根的路径。");
                break;
        }
        writer.WriteLine();
        WriteCommonOptions(writer);
        writer.WriteLine("  -h, --help            显示帮助");
        writer.WriteLine();
        WriteExitCodes(writer);
    }

    private static void WriteCommonOptions(TextWriter writer) {
        writer.WriteLine("选项:");
        writer.WriteLine("  --path <path>         目标路径（audit/analyze 可作位置参数；explain 必填）");
        writer.WriteLine("  --roots <yaml>        根清单 YAML（默认按约定推断）");
        writer.WriteLine("  --scope <dir>         只分析指定子目录范围");
        writer.WriteLine("  --format <json|text>  输出格式（默认 json）");
        writer.WriteLine("  --output <file>       完整报告输出路径");
        writer.WriteLine("  --fail-on <none|dead|new>  判定命中时的退出码策略（默认 none）");
        writer.WriteLine("  --baseline <file>     基线文件（--fail-on new 使用）");
        writer.WriteLine("  --simd <auto|off>     性能内核 SIMD 开关（默认 auto）");
        writer.WriteLine("  --jobs <n>            并行度（默认 CPU 核数）");
    }

    private static void WriteExitCodes(TextWriter writer) {
        writer.WriteLine("退出码:");
        writer.WriteLine("  0   分析完成（未命中 --fail-on）");
        writer.WriteLine("  2   命中 --fail-on 判据");
        writer.WriteLine("  3   子命令尚未实现");
        writer.WriteLine("  1   内部错误");
        writer.WriteLine("  64  用法错误");
    }
}

/// <summary>
/// deadcode 分析执行器：按子命令分发。
/// </summary>
internal static class DeadCodeRunner {
    /// <summary>
    /// 执行分析并返回退出码。
    /// </summary>
    /// <param name="options">解析后的选项。</param>
    /// <returns>进程退出码。</returns>
    public static async Task<int> ExecuteAsync(DeadCodeOptions options) {
        if (options.Command == "analyze") return await DeadCodeAnalyzeCommand.RunAsync(options).ConfigureAwait(false);
        if (options.Command == "audit") return await DeadCodeAuditCommand.RunAsync(options).ConfigureAwait(false);
        if (options.Command == "explain") return await DeadCodeExplainCommand.RunAsync(options).ConfigureAwait(false);
        Console.Error.WriteLine($"deadcode: 未知子命令 {options.Command}");
        return DeadCodeExitCodes.UsageError;
    }
}