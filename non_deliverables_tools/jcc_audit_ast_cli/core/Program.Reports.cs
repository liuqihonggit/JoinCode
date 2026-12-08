// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace JccAuditCli;

/// <summary>
/// jcc-audit CLI 入口
/// 用法:
///   审计: jcc-audit &lt;csproj-or-slnx-path&gt; [--analyzer-dir &lt;dir&gt;] [--output &lt;file&gt;] [--format json|text]
///   替换: jcc-audit replace &lt;csproj-or-slnx-path&gt; --rule &lt;JCC规则ID&gt; [--fix-all] [--dry-run]
/// </summary>
public static partial class Program {
    private static void PrintStripBomTextReport(BomStripReport report) {
        Console.WriteLine();
        Console.WriteLine("=== BOM 移除报告 ===");
        Console.WriteLine($"目录: {report.RootPath}");
        Console.WriteLine($"时间: {report.Timestamp:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"--- 遍历 ---");
        Console.WriteLine($"发现 .cs 文件: {report.TotalCsFiles}");
        Console.WriteLine($"跳过文件: {report.SkippedFiles}");
        Console.WriteLine($"实际扫描: {report.ScannedFiles}");
        Console.WriteLine($"跳过规则:");
        Console.WriteLine($"  排除目录: {string.Join(", ", BomStripper.ExcludedDirectories)}");
        Console.WriteLine($"  排除文件: {string.Join(", ", BomStripper.ExcludedFilePatterns)}");
        if (report.SkipTests) {
            Console.WriteLine($"  排除测试: {string.Join(", ", BomStripper.ExcludedTestMarkers)}");
        }
        Console.WriteLine($"--- 检测 ---");
        Console.WriteLine($"含 BOM 文件: {report.WithBomCount}");
        Console.WriteLine($"--- 处理 ---");
        Console.WriteLine($"已移除: {report.StrippedCount}{(report.DryRun ? " (DryRun，未实际写入)" : "")}");
        Console.WriteLine();

        if (report.Files.Count == 0) {
            Console.WriteLine("未发现含 UTF-8 BOM 的文件，编码格式统一。");
            return;
        }

        foreach (var file in report.Files) {
            Console.WriteLine($"  {file.FilePath}");
        }
    }

    private static void PrintStripBomUsage() {
        Console.WriteLine("jcc-audit strip-bom - 移除 .cs 文件 UTF-8 BOM");
        Console.WriteLine();
        Console.WriteLine("用法: jcc-audit strip-bom <directory> [选项]");
        Console.WriteLine();
        Console.WriteLine("参数:");
        Console.WriteLine("  <directory>            扫描目录路径");
        Console.WriteLine();
        Console.WriteLine("选项:");
        Console.WriteLine("  --dry-run              仅预览，不实际写入文件");
        Console.WriteLine("  --output <file>        输出 JSON 报告到文件");
        Console.WriteLine("  --format <json|text>   输出格式（默认 text）");
        Console.WriteLine("  --skip-tests           跳过测试/基准/Mock 项目");
        Console.WriteLine();
        Console.WriteLine("示例:");
        Console.WriteLine("  jcc-audit strip-bom .");
        Console.WriteLine("  jcc-audit strip-bom . --dry-run");
        Console.WriteLine("  jcc-audit strip-bom ./src --skip-tests");
        Console.WriteLine("  jcc-audit strip-bom . --format json --output bom-report.json");
    }

    private static void PrintLayerAuditTextReport(LayerAuditReport report) {
        Console.WriteLine();
        Console.WriteLine("=== 层依赖审计报告 ===");
        Console.WriteLine($"目标: {report.TargetPath}");
        Console.WriteLine($"时间: {report.Timestamp:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"总项目: {report.TotalProjects}");
        Console.WriteLine($"违规数: {report.TotalViolations}（{report.ErrorCount} Error）");
        Console.WriteLine();

        if (report.Violations.Count == 0) {
            Console.WriteLine("未发现层依赖违规，七层架构隔离良好。");
            return;
        }

        foreach (var v in report.Violations) {
            Console.WriteLine($"[{v.RuleId}] {v.Severity}: {v.Message}");
        }
    }

    private static void PrintTopFilesTextReport(FileLineReport report) {
        Console.WriteLine();
        Console.WriteLine("=== 大文件排行报告 ===");
        Console.WriteLine($"目录: {report.RootPath}");
        Console.WriteLine($"时间: {report.Timestamp:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"Top: {report.TopN}");
        Console.WriteLine($"阈值: {report.Threshold} 行");
        Console.WriteLine($"总 .cs 文件: {report.TotalCsFiles}");
        Console.WriteLine($"跳过文件: {report.SkippedFiles}");
        Console.WriteLine($"超过阈值: {report.FilesAboveThreshold} 个");
        Console.WriteLine();

        if (report.Files.Count == 0) {
            Console.WriteLine($"未发现超过 {report.Threshold} 行的文件，代码组织良好。");
            return;
        }

        var maxLineDigits = report.Files[0].LineCount.ToString().Length;

        for (var i = 0; i < report.Files.Count; i++) {
            var file = report.Files[i];
            var severity = file.LineCount >= 2000 ? "!!" : file.LineCount >= 1000 ? "! " : "  ";
            Console.WriteLine($"  {severity} {i + 1,2}. {file.LineCount.ToString().PadLeft(maxLineDigits)} 行 - {file.FilePath}");
        }

        Console.WriteLine();
        Console.WriteLine("  !! = 超过2000行（紧急拆分）  ! = 超过1000行（建议拆分）");
    }

    private static void PrintTopFilesUsage() {
        Console.WriteLine("jcc-audit top-files - 大文件排行");
        Console.WriteLine();
        Console.WriteLine("用法: jcc-audit top-files <directory> [选项]");
        Console.WriteLine();
        Console.WriteLine("参数:");
        Console.WriteLine("  <directory>            扫描目录路径");
        Console.WriteLine();
        Console.WriteLine("选项:");
        Console.WriteLine("  --top <N>              返回前 N 个大文件（默认 10）");
        Console.WriteLine("  --threshold <N>        最低行数阈值（默认 200）");
        Console.WriteLine("  --output <file>        输出 JSON 报告到文件");
        Console.WriteLine("  --format <json|text>   输出格式（默认 text）");
        Console.WriteLine("  --skip-tests           跳过测试/基准/Mock 项目");
        Console.WriteLine();
        Console.WriteLine("示例:");
        Console.WriteLine("  jcc-audit top-files .");
        Console.WriteLine("  jcc-audit top-files . --top 20 --threshold 500 --skip-tests");
        Console.WriteLine("  jcc-audit top-files ./src --format json --output top-files.json");
    }

    private static void PrintCtorAuditUsage() {
        Console.WriteLine("jcc-audit ctor-audit - 构造函数参数审计");
        Console.WriteLine();
        Console.WriteLine("用法: jcc-audit ctor-audit <csproj-or-slnx-path> [选项]");
        Console.WriteLine();
        Console.WriteLine("参数:");
        Console.WriteLine("  <csproj-or-slnx-path>  目标项目或解决方案路径");
        Console.WriteLine();
        Console.WriteLine("选项:");
        Console.WriteLine("  --threshold <N>        参数数量阈值（默认 8，超过则报告）");
        Console.WriteLine("  --output <file>        输出 JSON 报告到文件");
        Console.WriteLine("  --format <json|text>   输出格式（默认 text）");
        Console.WriteLine("  --skip-tests           跳过测试/基准/Mock 项目");
        Console.WriteLine();
        Console.WriteLine("示例:");
        Console.WriteLine("  jcc-audit ctor-audit JoinCode.slnx");
        Console.WriteLine("  jcc-audit ctor-audit JoinCode.slnx --threshold 5 --skip-tests");
        Console.WriteLine("  jcc-audit ctor-audit Brain.csproj --format json --output ctor-report.json");
    }

    private static void PrintCtorTextReport(ConstructorParamReport report) {
        Console.WriteLine();
        Console.WriteLine("=== 构造函数参数审计报告 ===");
        Console.WriteLine($"目标: {report.TargetPath}");
        Console.WriteLine($"时间: {report.Timestamp:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"阈值: {report.Threshold}");
        Console.WriteLine($"胖构造函数总数: {report.TotalFatCtors}");
        Console.WriteLine();

        if (report.Constructors.Count == 0) {
            Console.WriteLine("未发现胖构造函数，代码结构良好。");
            return;
        }

        // 按参数数量降序排列，分组展示
        foreach (var ctor in report.Constructors) {
            var severity = ctor.ParameterCount >= 12 ? "ERROR" : "WARN";
            Console.WriteLine($"  [{severity}] {ctor.ParameterCount} 个参数 - {ctor.ClassName}");
            Console.WriteLine($"    文件: {ctor.FilePath}:{ctor.LineNumber}");
            Console.WriteLine($"    签名: {ctor.ConstructorSignature}");
            Console.WriteLine($"    参数: {string.Join(", ", ctor.ParameterTypes)}");
            Console.WriteLine($"    建议: 考虑将相关参数聚合为中间件上下文，减少构造函数注入");
            Console.WriteLine();
        }
    }

    private static void PrintReplaceUsage() {
        Console.WriteLine("jcc-audit replace - AST 批量替换");
        Console.WriteLine();
        Console.WriteLine("用法: jcc-audit replace <csproj-or-slnx-path> --rule <JCC规则ID> [选项]");
        Console.WriteLine();
        Console.WriteLine("参数:");
        Console.WriteLine("  <csproj-or-slnx-path>  目标项目或解决方案路径");
        Console.WriteLine();
        Console.WriteLine("选项:");
        Console.WriteLine("  --rule <JCC规则ID>    要应用的规则（必须）");
        Console.WriteLine("  --fix-all              应用该规则的所有修复");
        Console.WriteLine("  --dry-run              仅预览，不实际写入文件");
        Console.WriteLine("  --analyzer-dir <dir>   分析器 DLL 目录");
        Console.WriteLine();
        Console.WriteLine("示例:");
        Console.WriteLine("  jcc-audit replace MyProject.csproj --rule JCC1001 --fix-all");
        Console.WriteLine("  jcc-audit replace JoinCode.slnx --rule JCC6002 --dry-run");
    }

    private static void PrintTextReport(AuditReport report) {
        Console.WriteLine();
        Console.WriteLine($"=== 审计报告 ===");
        Console.WriteLine($"目标: {report.TargetPath}");
        Console.WriteLine($"时间: {report.Timestamp:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"项目数: {report.TotalProjects}");
        Console.WriteLine($"诊断总数: {report.TotalDiagnostics}");
        Console.WriteLine();

        foreach (var project in report.Projects) {
            if (project.TotalDiagnostics == 0)
                continue;

            Console.WriteLine($"[{project.ProjectName}] {project.TotalDiagnostics} 条诊断 (W:{project.WarningCount} E:{project.ErrorCount} I:{project.InfoCount})");

            foreach (var diag in project.Diagnostics) {
                Console.WriteLine($"  {diag.RuleId} [{diag.Severity}] {diag.FilePath}:{diag.Line}:{diag.Column}");
                Console.WriteLine($"    {diag.Message}");
            }

            Console.WriteLine();
        }
    }

    private static string? GetArgValue(string[] args, string key) {
        for (var i = 0; i < args.Length - 1; i++) {
            if (args[i] == key)
                return args[i + 1];
        }

        return null;
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    private static string FindProjectRoot(string targetPath) {
        var dir = Path.GetDirectoryName(Path.GetFullPath(targetPath));

        while (!string.IsNullOrEmpty(dir)) {
            if (File.Exists(Path.Combine(dir, "JoinCode.slnx")) ||
                File.Exists(Path.Combine(dir, "JoinCode.sln"))) {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return Path.GetDirectoryName(Path.GetFullPath(targetPath))!;
}
}
