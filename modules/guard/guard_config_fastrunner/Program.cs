namespace Guard.Config.FastRunner;

/// <summary>
/// 开发期高频反馈宿主：直接实例化测试类，不经过 vstest/testhost/DI。
/// 预算口径见 ADR 0186：单用例冷启动 p95 ≤ 2s。
/// </summary>
internal static class Program {
    private const int ExitPassed = 0;
    private const int ExitFailed = 1;
    private const int ExitUsage = 2;

    private static readonly (string Name, Action Run)[] Cases = [
        ("ConfigLayerTests.Exists_SettingsNotNull_ReturnsTrue",
            static () => new ConfigLayerTests().Exists_SettingsNotNull_ReturnsTrue()),
        ("ConfigLayerTests.Exists_SettingsNull_ReturnsFalse",
            static () => new ConfigLayerTests().Exists_SettingsNull_ReturnsFalse()),
        ("ConfigLayerTests.TryGet_SearchProvidersApiKeyEnvVar_ReturnsTrueAndValue",
            static () => new ConfigLayerTests().TryGet_SearchProvidersApiKeyEnvVar_ReturnsTrueAndValue()),
        ("ConfigLayerTests.TryGet_SearchProvidersEndpointEnvVar_ReturnsTrueAndValue",
            static () => new ConfigLayerTests().TryGet_SearchProvidersEndpointEnvVar_ReturnsTrueAndValue()),
        ("ConfigLayerTests.TryGet_SearchProvidersPriority_ReturnsTrueAndString",
            static () => new ConfigLayerTests().TryGet_SearchProvidersPriority_ReturnsTrueAndString()),
        ("ConfigLayerTests.TryGet_SearchProvidersEnabled_ReturnsTrueAndString",
            static () => new ConfigLayerTests().TryGet_SearchProvidersEnabled_ReturnsTrueAndString()),
        ("ConfigLayerTests.TryGet_UnknownProvider_ReturnsFalse",
            static () => new ConfigLayerTests().TryGet_UnknownProvider_ReturnsFalse()),
        ("ConfigLayerTests.TryGet_UnknownField_ReturnsFalse",
            static () => new ConfigLayerTests().TryGet_UnknownField_ReturnsFalse()),
        ("ConfigLayerTests.TryGet_UnknownTopLevelNode_ReturnsFalse",
            static () => new ConfigLayerTests().TryGet_UnknownTopLevelNode_ReturnsFalse()),
        ("ConfigLayerTests.TryGet_SettingsNull_ReturnsFalse",
            static () => new ConfigLayerTests().TryGet_SettingsNull_ReturnsFalse()),
        ("ConfigLayerTests.TryGet_TooFewSegments_ReturnsFalse",
            static () => new ConfigLayerTests().TryGet_TooFewSegments_ReturnsFalse()),
    ];

    private static int Main(string[] args) {
        var selected = new List<string>();
        var list = false;
        var json = false;
        var selfTestFail = false;
        var repeat = 1;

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

        if (list) {
            PrintList(json);
            return ExitPassed;
        }

        var matched = selfTestFail
            ? [("SelfTest.AlwaysFails", (Action)(static () => throw new InvalidOperationException("self-test failure")))]
            : Select(selected);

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
            foreach (var (name, run) in matched) {
                var caseWatch = Stopwatch.StartNew();
                try {
                    run();
                    results.Add(new FastCaseResult(name, true, caseWatch.ElapsedMilliseconds, null));
                } catch (Exception ex) {
                    allPassed = false;
                    results.Add(new FastCaseResult(name, false, caseWatch.ElapsedMilliseconds,
                        $"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"));
                }
            }
            roundWatch.Stop();
            roundsMs.Add(roundWatch.ElapsedMilliseconds);
            lastResults = results;
        }

        var passed = lastResults.Count(result => result.Passed);
        var failed = lastResults.Count - passed;
        var output = new FastRunResult(
            allPassed,
            lastResults.Count,
            passed,
            failed,
            roundsMs[^1],
            [.. roundsMs],
            lastResults);

        PrintRun(output, json);
        return allPassed ? ExitPassed : ExitFailed;
    }

    private static (string Name, Action Run)[] Select(List<string> patterns) {
        if (patterns.Count == 0) {
            return Cases;
        }

        return [.. Cases.Where(testCase =>
            patterns.Any(pattern => testCase.Name.Contains(pattern, StringComparison.OrdinalIgnoreCase)))];
    }

    private static void PrintList(bool json) {
        if (json) {
            var payload = new FastCaseList([.. Cases.Select(testCase => testCase.Name)]);
            Console.WriteLine(JsonSerializer.Serialize(payload, FastRunnerJsonContext.Default.FastCaseList));
            return;
        }

        foreach (var (name, _) in Cases) {
            Console.WriteLine(name);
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
            用法: JoinCode.Guard.Config.FastRunner [选项]

              --list            列出已注册用例
              --case <pattern>  按子串匹配用例（可重复，省略则跑全部）
              --repeat <n>      重复 n 轮（默认 1；仅用于热态稳定性，不是冷启动判据）
              --json            输出 JSON（camelCase）
              --self-test-fail  故意失败，用于验证失败输出与退出码 1
              --help, -h        显示本帮助
            """);
    }
}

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