namespace Core.Prompts.Sections;

/// <summary>
/// 环境信息部分 - 动态获取当前开发环境信息
/// </summary>
[PromptSection(Name = "environment", IsDynamic = true)]
public static class EnvironmentSection {
    /// <summary>
    /// 获取环境信息部分的内容。
    /// </summary>
    /// <returns>环境信息文本；文件系统不可用时返回 <c>null</c>。</returns>
    public static string? GetContent() {
        var config = PromptConfigSnapshot.Current;
        var fs = config.FileSystem;
        if (fs is null) return null;

        var additionalInfo = config.AdditionalEnvInfo;
        var now = config.Clock?.GetLocalNow() ?? DateTime.Now;

        // 使用 EnvironmentSnapshot 统一采集环境信息（消除重复）
        var snapshot = EnvironmentSnapshot.CaptureQuick(fs);

        var items = new List<string> {
            SectionResources.RenderBlock("environment", "date_line", ("date", now.ToString("yyyy-MM-dd"))),
            SectionResources.RenderBlock("environment", "cwd_line", ("cwd", snapshot.WorkingDirectory ?? string.Empty)),
            SectionResources.RenderBlock("environment", "git_line", ("is_git", snapshot.IsGitRepo ? "是" : "否")),
            SectionResources.RenderBlock("environment", "platform_line", ("platform", snapshot.OsDescription ?? string.Empty)),
        };

        if (snapshot.ConsoleEncoding is not null) {
            var isUtf8 = snapshot.ConsoleEncoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase);
            items.Add(isUtf8
                ? SectionResources.RenderBlock("environment", "encoding_line", ("encoding", snapshot.ConsoleEncoding))
                : SectionResources.RenderBlock("environment", "encoding_warning_line", ("encoding", snapshot.ConsoleEncoding)));
        }

        var devTools = DetectDevTools();
        if (devTools.Count > 0) {
            items.Add(SectionResources.RenderBlock("environment", "tools_line", ("tools", string.Join(", ", devTools))));
        }

        if (!string.IsNullOrWhiteSpace(additionalInfo)) {
            items.Add(additionalInfo);
        }

        var result = new System.Text.StringBuilder();
        result.AppendLine(SectionResources.Block("environment", "title"));
        result.AppendLine(SectionResources.Block("environment", "intro"));
        foreach (var item in items) {
            result.AppendLine($" - {item}");
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// 创建环境信息提示词部分。
    /// </summary>
    /// <returns>动态系统提示词部分。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("environment", GetContent);

    private static List<string> DetectDevTools() {
        var tools = new List<string>();
        var detectors = new (string Name, string Cmd, string VersionArg)[]
        {
            ("Node.js", "node", "--version"),
            ("Python", "python", "--version"),
            ("Python3", "python3", "--version"),
            ("Go", "go", "version"),
            ("Rust", "rustc", "--version"),
            ("Java", "java", "-version"),
            ("dotnet", "dotnet", "--version"),
            ("PHP", "php", "--version"),
            ("Ruby", "ruby", "--version"),
        };

        foreach (var (name, cmd, arg) in detectors) {
            var version = TryDetectTool(cmd, [arg]);
            if (version is not null)
                tools.Add($"{name} {version}");
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            var psVersion = TryDetectTool("pwsh", ["-Command", "$PSVersionTable.PSVersion.ToString()"]);
            if (psVersion is not null)
                tools.Add($"PowerShell 7+ {psVersion}");
            else if (TryDetectTool("powershell", ["-Command", "$PSVersionTable.PSVersion.ToString()"]) is { } ps5)
                tools.Add($"Windows PowerShell {ps5}");
        }

        return tools;
    }

    private static string? TryDetectTool(string fileName, string[] args, IProcessService? processService = null) {
        try {
            if (processService is not null) {
                var options = new ProcessOptions {
                    FileName = fileName,
                    ArgumentList = args,
                    TimeoutMs = 3000
                };

                var procResult = Task.Run(() => processService.ExecuteAsync(options)).GetAwaiter().GetResult();  // style-allow: sync-block — 同步提示词章节契约: Compute() 提供同步快照
                var procOutput = string.IsNullOrWhiteSpace(procResult.StandardOutput) ? procResult.StandardError : procResult.StandardOutput;
                return string.IsNullOrWhiteSpace(procOutput) ? null : procOutput.Trim();
            }

            var psi = new System.Diagnostics.ProcessStartInfo {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var a in args)
                psi.ArgumentList.Add(a);
            using var process = System.Diagnostics.Process.Start(psi);
            if (process is null) return null;
            var stdout = process.StandardOutput.ReadToEnd();
            var errOutput = process.StandardError.ReadToEnd();
            process.WaitForExit(3000);
            var output = string.IsNullOrWhiteSpace(stdout) ? errOutput : stdout;
            return string.IsNullOrWhiteSpace(output) ? null : output.Trim();
        } catch (System.ComponentModel.Win32Exception) {
            return null;
        }
    }
}