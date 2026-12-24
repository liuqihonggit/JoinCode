namespace JccAuditCli;

/// <summary>
/// jcc-audit CLI 入口
/// 用法:
///   审计: jcc-audit &lt;csproj-or-slnx-path&gt; [--analyzer-dir &lt;dir&gt;] [--output &lt;file&gt;] [--format json|text]
///   替换: jcc-audit replace &lt;csproj-or-slnx-path&gt; --rule &lt;JCC规则ID&gt; [--fix-all] [--dry-run]
/// </summary>
public static partial class Program {
    /// <summary>
    /// 替换模式：应用 CodeFix 到磁盘文件
    /// </summary>
    private static async Task<int> RunReplaceCommand(string[] args) {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal)) {
            PrintReplaceUsage();
            return 0;
        }
        var targetPath = args[0];
        var rule = GetArgValue(args, "--rule") ?? string.Empty;
        var analyzerDir = GetArgValue(args, "--analyzer-dir") ?? string.Empty;
        var fixAll = args.Contains("--fix-all", StringComparer.Ordinal);
        var dryRun = args.Contains("--dry-run", StringComparer.Ordinal);
        if (string.IsNullOrEmpty(rule)) {
            Console.Error.WriteLine("必须指定 --rule <JCC规则ID>，如 --rule JCC1001");
            return 1;
        }
        if (string.IsNullOrEmpty(targetPath)) {
            Console.Error.WriteLine("必须指定目标项目或解决方案路径。");
            return 1;
        }
        var projectRoot = FindProjectRoot(targetPath);
        Console.WriteLine("=== JccAuditCli Replace ===");
        Console.WriteLine($"目标: {targetPath}");
        Console.WriteLine($"规则: {rule}");
        Console.WriteLine($"模式: {(fixAll ? "全部修复" : "逐个修复")}{(dryRun ? " (DryRun)" : "")}");
        var assets = LoadReplaceAssets(projectRoot, analyzerDir, rule);
        if (assets is null) return 1;
        var (analyzers, codeFixProviders) = assets.Value;
        var engine = new ReplaceEngine(analyzers, codeFixProviders);
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try {
            var (result, errorCode) = await ExecuteReplaceAsync(engine, targetPath, rule, fixAll, dryRun, cts.Token).ConfigureAwait(false);
            if (result is null) return errorCode ?? 1;
            return PrintReplaceResult(result, dryRun);
        } catch (OperationCanceledException) {
            Console.Error.WriteLine("替换超时（10 分钟限制）。");
            return 2;
        } catch (Exception ex) {
            Console.Error.WriteLine($"替换失败: {ex.Message}");
            return 1;
        }
    }

    private static void PrintUsage() {
        Console.WriteLine("jcc-audit - JCC 性能审计 CLI 工具");
        Console.WriteLine();
        Console.WriteLine("子命令按功能分三组：审计(Audit) / 修复(Fix) / 统计(Stats)");
        Console.WriteLine();
        Console.WriteLine("=== 审计组（Audit）— 扫描诊断，不修改文件 ===");
        Console.WriteLine("  jcc-audit [audit] <csproj-or-slnx> [选项]        JCC 规则审计（audit可省略）");
        Console.WriteLine("  jcc-audit ctor-audit <csproj-or-slnx> [选项]    构造函数参数审计");
        Console.WriteLine("  jcc-audit layer-audit <slnx> [选项]             层依赖审计");
        Console.WriteLine();
        Console.WriteLine("=== 死代码审计（DeadCode）— 只读，不修改文件 ===");
        Console.WriteLine("  jcc-audit deadcode <audit|analyze|explain> <path> [选项]  死代码/可达性审计");
        Console.WriteLine();
        Console.WriteLine("=== 修复组（Fix）— 修改源码文件 ===");
        Console.WriteLine("  jcc-audit replace <csproj-or-slnx> [选项]       AST 批量替换（应用 CodeFix）");
        Console.WriteLine("  jcc-audit strip-bom <directory> [选项]          移除 .cs 文件 UTF-8 BOM");
        Console.WriteLine("  jcc-audit sync-async <slnx> [选项]              async/await 同步化（移除 async，改签名）");
        Console.WriteLine("  jcc-audit fix-jcc3016 <slnx|sln|csproj> [选项]  JCC3016 检测+修复（共享检测器）");
        Console.WriteLine();
        Console.WriteLine("=== 统计组（Stats）— 信息查询排行 ===");
        Console.WriteLine("  jcc-audit top-files <directory> [选项]          大文件排行");
        Console.WriteLine();
        Console.WriteLine("通用选项:");
        Console.WriteLine("  --output <file>        输出 JSON 报告到文件");
        Console.WriteLine("  --format <json|text>   输出格式");
        Console.WriteLine("  --skip-tests           跳过测试/基准/Mock 项目");
        Console.WriteLine("  --dry-run              仅预览，不实际写入文件（replace/strip-bom）");
        Console.WriteLine("  -h, --help             显示帮助");
        Console.WriteLine();
        Console.WriteLine("审计组专属选项:");
        Console.WriteLine("  --analyzer-dir <dir>   分析器 DLL 目录（默认自动搜索）");
        Console.WriteLine("  --filter <JCC规则ID>  只输出指定规则的诊断（如 JCC3007，audit 专用）");
        Console.WriteLine("  --threshold <N>        参数数量阈值（ctor-audit 默认 8 / top-files 默认 200）");
        Console.WriteLine();
        Console.WriteLine("修复组专属选项:");
        Console.WriteLine("  --rule <JCC规则ID>    要应用的规则（如 JCC1001, JCC6002，replace 必须指定）");
        Console.WriteLine("  --fix-all              应用该规则的所有修复（replace）");
        Console.WriteLine();
        Console.WriteLine("统计组专属选项:");
        Console.WriteLine("  --top <N>              返回前 N 个大文件（top-files 默认 10）");
        Console.WriteLine();
        Console.WriteLine("退出码:");
        Console.WriteLine("  0  无诊断或仅 Info / 替换成功");
        Console.WriteLine("  1  参数错误");
        Console.WriteLine("  2  超时");
        Console.WriteLine("  3  有 Warning");
        Console.WriteLine("  4  有 Error");
        Console.WriteLine("  deadcode 子命令: 0 完成 / 2 命中 --fail-on / 1 内部错误 / 64 用法错误");
    }

    /// <summary>
    /// 构造函数参数审计模式：扫描胖构造函数，输出报告
    /// </summary>
    private static async Task<int> RunCtorAuditCommand(string[] args) {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal)) {
            PrintCtorAuditUsage();
            return 0;
        }

        var targetPath = args[0];
        var thresholdStr = GetArgValue(args, "--threshold") ?? "8";
        var outputPath = GetArgValue(args, "--output") ?? string.Empty;
        var format = GetArgValue(args, "--format") ?? "text";
        var skipTests = args.Contains("--skip-tests", StringComparer.Ordinal);

        if (!int.TryParse(thresholdStr, out var threshold) || threshold < 0) {
            Console.Error.WriteLine($"无效的阈值: {thresholdStr}，必须是正整数。");
            return 1;
        }

        if (string.IsNullOrEmpty(targetPath)) {
            Console.Error.WriteLine("必须指定目标项目或解决方案路径。");
            return 1;
        }

        Console.WriteLine("=== JccAuditCli 构造函数参数审计 ===");
        Console.WriteLine($"目标: {targetPath}");
        Console.WriteLine($"阈值: {threshold}");
        Console.WriteLine($"跳过测试: {skipTests}");

        var engine = new AuditEngine([]);
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));

        try {
            var report = await engine.AuditConstructorsAsync(targetPath, threshold, skipTests, cts.Token);

            // 输出结果
            var json = JsonSerializer.Serialize(report, AuditReportContext.Default.ConstructorParamReport);

            if (!string.IsNullOrEmpty(outputPath)) {
                await SafeFileIO.WriteAllTextAsync(outputPath, json);
                Console.WriteLine($"报告已写入: {outputPath}");
            }

            if (format == "json") {
                Console.WriteLine();
                Console.WriteLine(json);
            } else {
                PrintCtorTextReport(report);
            }

            // 退出码：有 >=12 参数的 Error 返回 4，有 >=8 的 Warning 返回 3
            var hasError = report.Constructors.Any(c => c.ParameterCount >= 12);
            var hasWarning = report.Constructors.Any(c => c.ParameterCount >= threshold);
            return hasError ? 4 : hasWarning ? 3 : 0;
        } catch (OperationCanceledException) {
            Console.Error.WriteLine("审计超时（10 分钟限制）。");
            return 2;
        } catch (ArgumentException ex) {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// 大文件排行模式：扫描指定目录下最高行数的文件
    /// </summary>
    private static async Task<int> RunTopFilesCommand(string[] args) {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal)) {
            PrintTopFilesUsage();
            return 0;
        }

        var targetPath = args[0];
        var topNStr = GetArgValue(args, "--top") ?? "10";
        var thresholdStr = GetArgValue(args, "--threshold") ?? "200";
        var outputPath = GetArgValue(args, "--output") ?? string.Empty;
        var format = GetArgValue(args, "--format") ?? "text";
        var skipTests = args.Contains("--skip-tests", StringComparer.Ordinal);

        if (!int.TryParse(topNStr, out var topN) || topN <= 0) {
            Console.Error.WriteLine($"无效的 Top N: {topNStr}，必须是正整数。");
            return 1;
        }

        if (!int.TryParse(thresholdStr, out var threshold) || threshold < 0) {
            Console.Error.WriteLine($"无效的阈值: {thresholdStr}，必须是非负整数。");
            return 1;
        }

        Console.WriteLine("=== JccAuditCli 大文件排行 ===");
        Console.WriteLine($"目录: {Path.GetFullPath(targetPath)}");
        Console.WriteLine($"Top: {topN}");
        Console.WriteLine($"阈值: {threshold} 行");
        Console.WriteLine($"跳过测试: {skipTests}");

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));

        try {
            var report = FileLineCounter.Scan(targetPath, topN, threshold, skipTests, cts.Token);

            var json = JsonSerializer.Serialize(report, AuditReportContext.Default.FileLineReport);

            if (!string.IsNullOrEmpty(outputPath)) {
                await SafeFileIO.WriteAllTextAsync(outputPath, json, cts.Token);
                Console.WriteLine($"报告已写入: {outputPath}");
            }

            if (format == "json") {
                Console.WriteLine();
                Console.WriteLine(json);
            } else {
                PrintTopFilesTextReport(report);
            }

            return report.Files.Count > 0 ? 3 : 0;
        } catch (OperationCanceledException) {
            Console.Error.WriteLine("扫描超时（5 分钟限制）。");
            return 2;
        } catch (ArgumentException ex) {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// 层依赖审计模式：检测七层架构违规引用
    /// </summary>
    private static async Task<int> RunLayerAuditCommand(string[] args) {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal)) {
            Console.WriteLine("用法: jcc-audit layer-audit <slnx-path> [--format json|text] [--output <file>] [--skip-tests]");
            return 0;
        }

        var targetPath = args[0];
        var outputPath = GetArgValue(args, "--output") ?? string.Empty;
        var format = GetArgValue(args, "--format") ?? "text";
        var skipTests = args.Contains("--skip-tests", StringComparer.Ordinal);

        if (string.IsNullOrEmpty(targetPath)) {
            Console.Error.WriteLine("必须指定解决方案路径。");
            return 1;
        }

        Console.WriteLine("=== JccAuditCli 层依赖审计 ===");
        Console.WriteLine($"目标: {targetPath}");
        Console.WriteLine($"跳过测试: {skipTests}");

        var engine = new AuditEngine([]);
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));

        try {
            var report = await engine.AuditLayersAsync(targetPath, skipTests, cts.Token);

            var json = JsonSerializer.Serialize(report, AuditReportContext.Default.LayerAuditReport);

            if (!string.IsNullOrEmpty(outputPath)) {
                await SafeFileIO.WriteAllTextAsync(outputPath, json);
                Console.WriteLine($"报告已写入: {outputPath}");
            }

            if (format == "json") {
                Console.WriteLine();
                Console.WriteLine(json);
            } else {
                PrintLayerAuditTextReport(report);
            }

            return report.ErrorCount > 0 ? 4 : report.TotalViolations > 0 ? 3 : 0;
        } catch (OperationCanceledException) {
            Console.Error.WriteLine("审计超时（10 分钟限制）。");
            return 2;
        } catch (ArgumentException ex) {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// BOM 移除模式：扫描指定目录下所有 .cs 文件，移除 UTF-8 BOM
    /// </summary>
    private static async Task<int> RunStripBomCommand(string[] args) {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal)) {
            PrintStripBomUsage();
            return 0;
        }

        var targetPath = args[0];
        var outputPath = GetArgValue(args, "--output") ?? string.Empty;
        var format = GetArgValue(args, "--format") ?? "text";
        var dryRun = args.Contains("--dry-run", StringComparer.Ordinal);
        var skipTests = args.Contains("--skip-tests", StringComparer.Ordinal);

        if (string.IsNullOrEmpty(targetPath)) {
            Console.Error.WriteLine("必须指定扫描目录路径。");
            return 1;
        }

        Console.WriteLine("=== JccAuditCli BOM 移除 ===");
        Console.WriteLine($"目录: {Path.GetFullPath(targetPath)}");
        Console.WriteLine($"模式: {(dryRun ? "预览 (DryRun)" : "实际写入")}");
        Console.WriteLine($"跳过测试: {skipTests}");

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));

        try {
            var report = await BomStripper.Strip(targetPath, dryRun, skipTests, cts.Token).ConfigureAwait(false);

            var json = JsonSerializer.Serialize(report, AuditReportContext.Default.BomStripReport);

            if (!string.IsNullOrEmpty(outputPath)) {
                await SafeFileIO.WriteAllTextAsync(outputPath, json).ConfigureAwait(false);
                Console.WriteLine($"报告已写入: {outputPath}");
            }

            if (format == "json") {
                Console.WriteLine();
                Console.WriteLine(json);
            } else {
                PrintStripBomTextReport(report);
            }

            return report.StrippedCount > 0 ? 3 : 0;
        } catch (OperationCanceledException) {
            Console.Error.WriteLine("扫描超时（5 分钟限制）。");
            return 2;
        } catch (ArgumentException ex) {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static (List<Microsoft.CodeAnalysis.Diagnostics.DiagnosticAnalyzer> Analyzers, List<Microsoft.CodeAnalysis.CodeFixes.CodeFixProvider> Providers)? LoadReplaceAssets(
        string projectRoot, string analyzerDir, string rule) {
        if (string.IsNullOrEmpty(analyzerDir)) {
            analyzerDir = AnalyzerLoader.FindAnalyzerDirectory(projectRoot);
            if (string.IsNullOrEmpty(analyzerDir)) {
                Console.Error.WriteLine("未找到分析器 DLL。请先用 build.ps1 构建项目，或用 --analyzer-dir 指定路径。");
                return null;
            }
        }
        var analyzers = AnalyzerLoader.LoadAnalyzers(analyzerDir);
        if (analyzers.Count == 0) { Console.Error.WriteLine("未加载到任何分析器。"); return null; }
        var codeFixProviders = AnalyzerLoader.LoadCodeFixProviders(analyzerDir);
        Console.WriteLine($"已加载 {codeFixProviders.Count} 个 CodeFixProvider");
        if (codeFixProviders.Count == 0) { Console.Error.WriteLine("未找到 CodeFixProvider。请确保 CodeFixes.dll 已构建。"); return null; }
        if (codeFixProviders.Any(p => p.FixableDiagnosticIds.Contains(rule))) return (analyzers, codeFixProviders);
        Console.Error.WriteLine($"规则 {rule} 没有对应的 CodeFixProvider。");
        Console.Error.WriteLine($"可用的 CodeFixProvider 规则: {string.Join(", ", codeFixProviders.SelectMany(p => p.FixableDiagnosticIds).Distinct())}");
        return null;
    }

    private static async Task<(ReplaceResult? Result, int? ErrorCode)> ExecuteReplaceAsync(
        ReplaceEngine engine, string targetPath, string rule, bool fixAll, bool dryRun, CancellationToken ct) {
        var ext = Path.GetExtension(targetPath).ToLowerInvariant();
        if (ext == ".slnx" || ext == ".sln") {
            return (await engine.ReplaceSolutionAsync(targetPath, rule, fixAll, dryRun, ct), null);
        }
        if (ext == ".csproj") return (await engine.ReplaceProjectAsync(targetPath, rule, fixAll, dryRun, ct), null);
        Console.Error.WriteLine($"不支持的文件类型: {ext}。请提供 .csproj 或 .slnx 文件。");
        return (null, 1);
    }

    private static int PrintReplaceResult(ReplaceResult result, bool dryRun) {
        Console.WriteLine();
        Console.WriteLine("=== 替换结果 ===");
        foreach (var pr in result.ProjectResults) {
            if (pr.DiagnosticsFound == 0 && pr.FixesApplied == 0) continue;
            Console.WriteLine($"[{pr.ProjectName}] 诊断: {pr.DiagnosticsFound}, 修复: {pr.FixesApplied}");
            foreach (var file in pr.ModifiedFiles) Console.WriteLine($"  修改: {file}");
        }
        if (dryRun) Console.WriteLine("(DryRun 模式，未实际写入文件)");
        else if (result.ApplySuccess == true) Console.WriteLine($"成功写入 {result.TotalFixesApplied} 处修复。");
        else if (result.ApplySuccess == false) { Console.Error.WriteLine("应用更改失败。"); return 1; }
        return 0;
    }

}
