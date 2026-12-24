namespace Services.SystemActuator;

/// <summary>
/// PowerShell 系统执行器 — 合并原 PowerShellProvider + PowerShellCapabilityProvider
/// </summary>
public sealed class PowerShellSystemActuator : SystemActuatorBase {
    /// <summary>指定 PowerShell 可执行文件路径的环境变量名</summary>
    public const string PowerShellPathEnvVar = "JCC_POWERSHELL_PATH";

    private string? _currentSandboxTmpDir;

    /// <summary>是否为 PowerShell Core（pwsh）— 否则为 Windows 自带 Desktop PowerShell</summary>
    public bool IsCore => Capability.IsPowerShellCore;

    /// <summary>
    /// 构造 PowerShell 系统执行器实例
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="sandboxManager">沙箱管理器</param>
    /// <param name="preventSleepService">防休眠服务</param>
    /// <param name="config">Shell 执行配置</param>
    /// <param name="toolUseId">工具使用 ID（用于追踪）</param>
    /// <param name="spanId">跨度 ID（用于链路追踪）</param>
    public PowerShellSystemActuator(
        IFileSystem fs,
        ILogger? logger = null,
        ISandboxManager? sandboxManager = null,
        IPreventSleepService? preventSleepService = null,
        ShellExecutionConfig? config = null,
        ToolUseId? toolUseId = null,
        string? spanId = null)
        : base(SystemActuatorKind.PowerShell, fs, logger, sandboxManager, preventSleepService, config, toolUseId, spanId) { }

    /// <summary>
    /// 检测 PowerShell 能力并注册到基类静态缓存
    /// </summary>
    public static SystemActuatorCapability CreateCapability(IFileSystem fs, ILogger? logger = null) {
        var shellPath = ResolveShellPathStatic(fs, logger);
        var version = DetectVersionStatic(shellPath, logger);
        var isCore = shellPath.Contains("pwsh", StringComparison.OrdinalIgnoreCase)
            || version.StartsWith('7') || version.StartsWith('6');
        var displayName = isCore ? $"PowerShell Core {version}" : $"PowerShell Desktop {version}";

        var capability = new SystemActuatorCapability {
            Kind = SystemActuatorKind.PowerShell,
            ShellPath = shellPath,
            Version = version,
            DisplayName = displayName,
            Detached = false,
            IsPowerShellCore = isCore,
        };

        SystemActuatorBase.RegisterCapability(capability);
        return capability;
    }

    private static string ResolveShellPathStatic(IFileSystem fs, ILogger? logger) {
        if (!OperatingSystem.IsWindows()) return "pwsh";

        var envPath = Environment.GetEnvironmentVariable(PowerShellPathEnvVar);
        if (!string.IsNullOrEmpty(envPath) && fs.FileExists(envPath)) return envPath;

        try {
            var psi = SystemActuatorBase.SharedBuilder.Build(new ProcessOptions {
                FileName = "where.exe",
                ArgumentList = ["pwsh.exe"],
                RedirectStandardError = false,
            });
            using var p = Process.Start(psi);
            if (p is not null) {
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                var paths = p.ExitCode == 0
                    ? output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    : [];
                if (paths.Length > 0) return paths[0].Trim();
            }
        } catch (Exception ex) { logger?.LogDebug(ex, "where.exe pwsh.exe failed"); }

        var commonPath = @"C:\Program Files\PowerShell\7\pwsh.exe";
        if (fs.FileExists(commonPath)) return commonPath;

        // 回退到 Windows 自带的 Desktop PowerShell 是**可用**的降级路径，不是故障 ——
        // 大多数没装 PowerShell 7 的机器都会走到这里，每次启动都打 Warning 属于噪音。
        logger?.LogInformation("未找到 PowerShell(pwsh), 使用系统自带 powershell.exe. 如需指定版本可设置环境变量 {EnvVar}.", PowerShellPathEnvVar);
        return "powershell.exe";
    }

    private static string DetectVersionStatic(string shellPath, ILogger? logger) {
        try {
            var psi = SystemActuatorBase.SharedBuilder.Build(new ProcessOptions {
                FileName = shellPath,
                ArgumentList = ["-NoProfile", "-NonInteractive", "-Command", "$PSVersionTable.PSVersion.ToString()"],
                RedirectStandardError = false,
                SkipArgumentValidation = true,
            });
            using var p = Process.Start(psi);
            if (p is null) return "unknown";
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            var version = output?.Trim();
            return string.IsNullOrEmpty(version) ? "unknown" : version;
        } catch { return "unknown"; }
    }

    /// <inheritdoc />
    public override Task<SystemActuatorExecCommandResult> BuildExecCommandAsync(
        string command, SystemActuatorExecOptions options, CancellationToken cancellationToken = default) {
        _currentSandboxTmpDir = options.UseSandbox ? options.SandboxTmpDir : null;

        var cwdFilePath = options.UseSandbox && options.SandboxTmpDir is not null
            ? Path.Combine(options.SandboxTmpDir, $"jcc-pwd-ps-{options.SessionId}")
            : Path.Combine(Path.GetTempPath(), $"jcc-pwd-ps-{options.SessionId}");

        var escapedCwdFilePath = cwdFilePath.Replace("'", "''");

        var cwdTracking = $"\n; $_ec = if ($null -ne $LASTEXITCODE) {{ $LASTEXITCODE }} elseif ($?) {{ 0 }} else {{ 1 }}"
            + $"\n; (Get-Location).Path | Out-File -FilePath '{escapedCwdFilePath}' -Encoding utf8 -NoNewline"
            + "\n; exit $_ec";

        var psCommand = command + cwdTracking;

        var commandString = options.UseSandbox
            ? BuildSandboxEncodedCommand(psCommand)
            : psCommand;

        Logger?.LogDebug("PowerShellSystemActuator: built command for session {SessionId}, sandbox={UseSandbox}",
            options.SessionId, options.UseSandbox);

        return Task.FromResult(new SystemActuatorExecCommandResult {
            CommandString = commandString,
            CwdFilePath = cwdFilePath
        });
    }

    /// <inheritdoc />
    public override string[] GetSpawnArgs(string commandString)
        => ["-NoProfile", "-NonInteractive", "-Command", commandString];

    /// <inheritdoc />
    protected override void AppendExtraEnvironmentVariables(
        Dictionary<string, string> env, string command) {
        if (_currentSandboxTmpDir is not null) {
            env["TMPDIR"] = _currentSandboxTmpDir;
            env["JCC_TMPDIR"] = _currentSandboxTmpDir;
        }
    }

    private string BuildSandboxEncodedCommand(string psCommand) {
        var encoded = EncodePowerShellCommand(psCommand);
        var escapedPath = ShellPath.Replace("'", "'\\''");
        return $"'{escapedPath}' -NoProfile -NonInteractive -EncodedCommand {encoded}";
    }

    internal static string EncodePowerShellCommand(string psCommand) {
        var utf16LeBytes = Encoding.Unicode.GetBytes(psCommand);
        return Convert.ToBase64String(utf16LeBytes);
    }
}