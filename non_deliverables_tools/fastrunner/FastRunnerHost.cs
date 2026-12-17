namespace JoinCode.FastRunnerHosting;

/// <summary>
/// 开发期高频反馈宿主的共享实现：直接调用源生成器产出的用例注册表。
/// 预算口径见 ADR 0186：单用例冷启动 p95 ≤ 2s。
/// </summary>
public static class FastRunnerHost {
    private const int ExitPassed = 0;
    private const int ExitFailed = 1;
    private const int ExitUsage = 2;

    /// <summary>
    /// 执行 runner；退出码 0=通过，1=用例失败，2=参数错误。
    /// </summary>
    public static int Run(string[] args, FastCase[] cases) {
        var parseExit = ParseOptions(args, out var selected, out var list, out var json, out var selfTestFail, out var repeat);
        if (parseExit is { } exit) {
            return exit;
        }

        if (list) {
            PrintList(cases, json);
            return ExitPassed;
        }

        var matched = selfTestFail
            ? new[] { new FastCase("SelfTest.AlwaysFails", static () => throw new InvalidOperationException("self-test failure")) }
            : Select(cases, selected);

        if (matched.Length == 0) {
            Console.Error.WriteLine($"没有匹配的用例: {string.Join(", ", selected)}");
            return ExitUsage;
        }

        var allPassed = true;
        var roundsMs = new List<long>(repeat);
        IReadOnlyList<FastCaseResult> lastResults = [];

        for (var round = 0; round < repeat; round++) {
            var roundWatch = Stopwatch.StartNew();
            var results = new List<FastCaseResult>(matched.Length);
            foreach (var testCase in matched) {
                var caseWatch = Stopwatch.StartNew();
                try {
                    testCase.Run();
                    results.Add(new FastCaseResult(testCase.Name, true, caseWatch.ElapsedMilliseconds, null));
                } catch (Exception ex) {
                    allPassed = false;
                    results.Add(new FastCaseResult(testCase.Name, false, caseWatch.ElapsedMilliseconds,
                        $"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"));
                }
            }
            roundWatch.Stop();
            roundsMs.Add(roundWatch.ElapsedMilliseconds);
            lastResults = results;
        }

        var passed = lastResults.Count(result => result.Passed);
        var output = new FastRunResult(
            allPassed,
            lastResults.Count,
            passed,
            lastResults.Count - passed,
            roundsMs[^1],
            [.. roundsMs],
            lastResults);

        PrintRun(output, json);
        return allPassed ? ExitPassed : ExitFailed;
    }

    private static int? ParseOptions(
        string[] args, out List<string> selected, out bool list, out bool json, out bool selfTestFail, out int repeat) {
        selected = [];
        list = false;
        json = false;
        selfTestFail = false;
        repeat = 1;
        for (var i = 0; i < args.Length; i++) {
            switch (args[i]) {
                case "--list":
                    list = true;
                    break;
                case "--json":
                    json = true;
                    break;
                case "--case":
                    if (++i >= args.Length) {
                        return Usage("--case 需要匹配串");
                    }
                    selected.Add(args[i]);
                    break;
                case "--repeat":
                    if (++i >= args.Length || !int.TryParse(args[i], out repeat) || repeat < 1) {
                        return Usage("--repeat 需要正整数");
                    }
                    break;
                case "--self-test-fail":
                    selfTestFail = true;
                    break;
                case "--help" or "-h":
                    PrintUsage();
                    return ExitPassed;
                default:
                    return Usage($"未知参数: {args[i]}");
            }
        }
        return null;
    }

    private static FastCase[] Select(FastCase[] cases, List<string> patterns) {
        if (patterns.Count == 0) {
            return cases;
        }

        return [.. cases.Where(testCase =>
            patterns.Any(pattern => testCase.Name.Contains(pattern, StringComparison.OrdinalIgnoreCase)))];
    }

    private static void PrintList(FastCase[] cases, bool json) {
        if (json) {
            var payload = new FastCaseList([.. cases.Select(testCase => testCase.Name)]);
            Console.WriteLine(JsonSerializer.Serialize(payload, FastRunnerJsonContext.Default.FastCaseList));
            return;
        }

        foreach (var testCase in cases) {
            Console.WriteLine(testCase.Name);
        }
    }

    private static void PrintRun(FastRunResult output, bool json) {
        if (json) {
            Console.WriteLine(JsonSerializer.Serialize(output, FastRunnerJsonContext.Default.FastRunResult));
            return;
        }

        foreach (var result in output.Cases) {
            Console.WriteLine($"{(result.Passed ? "PASS" : "FAIL")} {result.Name} {result.ElapsedMs}ms");
        }
        Console.WriteLine(
            $"total={output.Total} passed={output.Passed} failed={output.Failed} " +
            $"last_round_ms={output.LastRoundMs} rounds_ms=[{string.Join(", ", output.RoundsMs)}]");

        foreach (var result in output.Cases.Where(result => !result.Passed)) {
            Console.Error.WriteLine($"{result.Name}{Environment.NewLine}{result.Error}");
        }
    }

    private static int Usage(string message) {
        Console.Error.WriteLine(message);
        PrintUsage();
        return ExitUsage;
    }

    private static void PrintUsage() {
        Console.WriteLine("""
            用法: <domain>.FastRunner [选项]

              --list            列出源生成器注册的用例
              --case <pattern>  按子串匹配用例（可重复，省略则跑全部）
              --repeat <n>      重复 n 轮（默认 1；仅用于热态稳定性，不是冷启动判据）
              --json            输出 JSON（camelCase）
              --self-test-fail  故意失败，用于验证失败输出与退出码 1
              --help, -h        显示本帮助
            """);
    }
}

/// <summary>一条可执行用例：名称 + 直接调用测试方法的委托。</summary>
public sealed record FastCase(string Name, Action Run);

internal sealed record FastCaseResult(string Name, bool Passed, long ElapsedMs, string? Error);

internal sealed record FastRunResult(
    bool AllPassed,
    int Total,
    int Passed,
    int Failed,
    long LastRoundMs,
    long[] RoundsMs,
    IReadOnlyList<FastCaseResult> Cases);

internal sealed record FastCaseList(string[] Cases);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FastRunResult))]
[JsonSerializable(typeof(FastCaseList))]
internal sealed partial class FastRunnerJsonContext : JsonSerializerContext;