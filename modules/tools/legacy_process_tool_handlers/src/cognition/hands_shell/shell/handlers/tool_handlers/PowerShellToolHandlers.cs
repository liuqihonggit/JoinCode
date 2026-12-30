namespace Tools.Handlers;

/// <summary>
/// PowerShell 专用工具处理器 — 对齐 TS PowerShellTool
/// 统一走中间件管道，与 ShellToolHandlers 共享验证、后台化、输出格式化逻辑
/// 继承 ShellToolBase 获得 PowerShell 门控、进程看护、压缩标记
/// </summary>
[McpToolDispatch(ToolCategory.PowerShell)]
public class PowerShellToolHandlers : ShellToolBase {
    private readonly MiddlewarePipeline<ShellPipelineContext> _pipeline;
    private readonly ISystemActuatorRegistry _registry;
    private readonly IFileOperationService _fileOperationService;
    private readonly IFileSystem _fs;
    private readonly ILogger? _logger;
    private readonly ITelemetryService? _telemetryService;
    private readonly IPsPermissionChecker? _psPermissionChecker;
    private readonly IPsDestructiveCommandChecker? _psDestructiveCommandChecker;

    /// <summary>
    /// 工具名称 — PowerShell
    /// </summary>
    public override string ToolName => ShellToolNameEnumConstants.Powershell;

    /// <summary>
    /// 构造 PowerShell 工具处理器
    /// </summary>
    /// <param name="pipeline">中间件管道</param>
    /// <param name="registry">系统执行器注册表</param>
    /// <param name="fileOperationService">文件操作服务</param>
    /// <param name="fs">文件系统</param>
    /// <param name="logger">日志器（可选）</param>
    /// <param name="gateService">Shell 工具门控服务（可选）</param>
    /// <param name="watchdog">进程看护（可选）</param>
    /// <param name="telemetryService">遥测服务（可选）</param>
    /// <param name="psPermissionChecker">PowerShell 权限检查器（可选）</param>
    /// <param name="psDestructiveCommandChecker">PowerShell 破坏性命令检查器（可选）</param>
    public PowerShellToolHandlers(
        MiddlewarePipeline<ShellPipelineContext> pipeline,
        ISystemActuatorRegistry registry,
        IFileOperationService fileOperationService,
        IFileSystem fs,
        ILogger? logger = null,
        IShellToolGateService? gateService = null,
        IShellProcessWatchdog? watchdog = null,
        ITelemetryService? telemetryService = null,
        IPsPermissionChecker? psPermissionChecker = null,
        IPsDestructiveCommandChecker? psDestructiveCommandChecker = null)
        : base(gateService, watchdog) {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fileOperationService = fileOperationService ?? throw new ArgumentNullException(nameof(fileOperationService));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _logger = logger;
        _telemetryService = telemetryService;
        _psPermissionChecker = psPermissionChecker;
        _psDestructiveCommandChecker = psDestructiveCommandChecker;
    }

    /// <summary>
    /// 执行 PowerShell 命令 — 对齐 TS PowerShellTool
    /// 统一走中间件管道：验证 → PS权限检查 → 后台判断 → 执行 → 输出格式化
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.Powershell, "Execute a PowerShell command. The description parameter briefly describes the command purpose", "execution")]
    public async Task<ToolResult> PowerShellAsync(
        [McpToolParameter("PowerShell command to execute")] string command,
        [McpToolParameter("Brief description of the command purpose", Required = false)] string? description = null,
        [McpToolParameter("Timeout in milliseconds, default 180000ms (3 minutes)", Required = false, DefaultValue = "180000")] int? timeout = null,
        [McpToolParameter("Working directory, defaults to current directory", Required = false)] string? working_directory = null,
        [McpToolParameter("Run in background (do not wait for completion)", Required = false, DefaultValue = "false")] bool? run_in_background = null,
        [McpToolParameter("Enable auto-backgrounding on timeout", Required = false, DefaultValue = "true")] bool? auto_background = null,
        [McpToolParameter("Override sandbox mode for this command", Required = false, DefaultValue = "false")] bool? dangerously_disable_sandbox = null,
        CancellationToken cancellationToken = default,
        ToolProgressCallback? onProgress = null) {
        try {
            var gateResult = CheckGate(SystemActuatorKind.PowerShell);
            if (gateResult is not null) return gateResult;

            var actuator = _registry.Get(SystemActuatorKind.PowerShell);
            var workDir = string.IsNullOrEmpty(working_directory) ? _fs.GetCurrentDirectory() : working_directory;
            var rejection = await ValidatePowerShellExecutionAsync(command, workDir, actuator.ShellPath, cancellationToken).ConfigureAwait(false);
            if (rejection is not null) return rejection;

            var context = CreateShellContext(command, actuator, description, timeout, workDir,
                run_in_background, auto_background, dangerously_disable_sandbox, cancellationToken, onProgress);
            await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
            var result = context.Result ?? ToolResultBuilder.PipelineNoResult();
            if (!ShellPathRetryHelper.IsPathError(result)) return result;

            var normalizedCommand = ShellPathRetryHelper.TryNormalizeCommand(command, toForwardSlash: false);
            if (normalizedCommand is null) return result;
            var retryContext = CreateShellContext(normalizedCommand, actuator, description, timeout, workDir,
                run_in_background, auto_background, dangerously_disable_sandbox, cancellationToken, onProgress);
            await _pipeline.ExecuteAsync(retryContext, cancellationToken).ConfigureAwait(false);
            var retryResult = retryContext.Result;
            return retryResult is not null && !retryResult.IsError ? retryResult : result;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult(ShellToolNameEnumConstants.Powershell, ex, _logger, "command", command);
        }
    }

    private async Task<ToolResult?> ValidatePowerShellExecutionAsync(
        string command, string workDir, string shellPath, CancellationToken cancellationToken) {
        var deletionRejection = PowerShellDeletionGuard.Validate(CommandLine.From(command), shellPath);
        if (deletionRejection is not null) {
            var deletionDiag = ToolDiagnostic.Create("PowerShellDeletionBlocked", deletionRejection,
                [new DiagnosticDetail("command", command)],
                ["改用 delete_path（结构化删除）；PowerShell 删除在任何版本下都不是删除主通道（ADR 0214）。"]);
            return ToolResultBuilder.Error().WithText(deletionRejection).WithDiagnostic(deletionDiag).Build();
        }
        var fileScriptRejection = await ScanPowerShellFileScriptAsync(command, workDir, cancellationToken).ConfigureAwait(false);
        if (fileScriptRejection is not null) return fileScriptRejection;
        if (string.IsNullOrWhiteSpace(command)) {
            var emptyDiag = BuildCommandEmptyDiagnostic();
            return ToolResultBuilder.Error().WithText(emptyDiag.FormattedMessage).WithDiagnostic(emptyDiag).Build();
        }
        if (_psPermissionChecker is not null) {
            var permResult = _psPermissionChecker.CheckPermission(command, workDir, [], [], [], [], [], false);
            if (permResult.Behavior == PermissionBehavior.Deny || permResult.Behavior == PermissionBehavior.Ask) {
                var permWarning = BuildPsPermissionWarning(permResult.Behavior, permResult.Message, permResult.Suggestions);
                RecordPsmetrics("ps_enhanced", permResult.Behavior == PermissionBehavior.Deny ? "denied" : "ask");
                var permDiag = BuildPermissionDeniedDiagnostic(permResult, permWarning);
                return ToolResultBuilder.Error().WithText(permDiag.FormattedMessage).WithDiagnostic(permDiag).Build();
            }
        }
        if (_psDestructiveCommandChecker is not null) {
            var psWarning = _psDestructiveCommandChecker.GetDestructiveCommandWarning(command);
            if (psWarning != null) {
                var warning = new StringBuilder();
                warning.AppendLine($"{StatusSymbol.Warning.ToValue()} Potentially dangerous command detected");
                warning.AppendLine();
                warning.AppendLine(psWarning);
                warning.AppendLine();
                warning.AppendLine("If you are sure you want to execute this command, re-invoke and confirm you understand the risks.");
                RecordPsmetrics("ps_enhanced", "dangerous");
                var dangerDiag = BuildDestructiveCommandDiagnostic(command, psWarning, warning.ToString());
                return ToolResultBuilder.Error().WithText(dangerDiag.FormattedMessage).WithDiagnostic(dangerDiag).Build();
            }
        }
        return null;
    }

    private ShellPipelineContext CreateShellContext(
        string command, ISystemActuator actuator, string? description, int? timeout, string workDir,
        bool? runInBackground, bool? autoBackground, bool? dangerouslyDisableSandbox,
        CancellationToken cancellationToken, ToolProgressCallback? onProgress) => new() {
        Command = command,
        Provider = actuator,
        Description = description,
        Timeout = timeout,
        TimeoutPolicy = TimeoutPolicy,
        WorkingDirectory = workDir,
        Background = runInBackground,
        AutoBackground = autoBackground,
        DangerouslyDisableSandbox = dangerouslyDisableSandbox,
        CancellationToken = cancellationToken,
        OnProgress = onProgress,
    };

    /// <summary>
    /// 执行PowerShell脚本文件
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.PowershellScript, "Execute PowerShell script file (.ps1)", "execution")]
    public async Task<ToolResult> PowerShellScriptAsync(
        [McpToolParameter("Script file path")] string script_path,
        [McpToolParameter("Script arguments (optional)", Required = false)] string? arguments = null,
        [McpToolParameter("Do not load PowerShell profile", Required = false, DefaultValue = "true")] bool? no_profile = null,
        [McpToolParameter("Execution policy", Required = false)] string? execution_policy = null,
        [McpToolParameter("Timeout in milliseconds", Required = false, DefaultValue = "60000")] int? timeout = null,
        [McpToolParameter("Working directory", Required = false)] string? working_directory = null,
        CancellationToken cancellationToken = default) {
        try {
            var gateResult = CheckGate(SystemActuatorKind.PowerShell);
            if (gateResult is not null) return gateResult;

            if (await ValidateScriptForExecutionAsync(script_path, cancellationToken).ConfigureAwait(false) is { } scriptError)
                return scriptError;

            // 构建PowerShell参数
            var fullCommand = BuildPowerShellScriptCommand(script_path, arguments, no_profile, execution_policy);

            var result = await _registry.Get(SystemActuatorKind.PowerShell).ExecuteAsync(
                fullCommand,
                timeout ?? 60000,
                working_directory,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.Interrupted) {
                RecordPsmetrics("ps_script", "interrupted");
                var intDiag = BuildScriptInterruptedDiagnostic(script_path, result.Stderr);
                return ToolResultBuilder.Error().WithText(intDiag.FormattedMessage).WithDiagnostic(intDiag)
                    .WithEntityMetadata(ShellOutputMiddleware.BuildShellEntityMetadata(result))
                    .Build();
            }

            var output = ShellOutputMiddleware.BuildOutputResponse(result);

            if (!result.Success) {
                RecordPsmetrics("ps_script", "failed");
                var failDiag = BuildScriptFailedDiagnostic(script_path, output);
                return ToolResultBuilder.Error().WithText(failDiag.FormattedMessage).WithDiagnostic(failDiag)
                    .WithEntityMetadata(ShellOutputMiddleware.BuildShellEntityMetadata(result))
                    .Build();
            }

            RecordPsmetrics("ps_script", "ok");
            return ToolResultBuilder.Success().WithText(output)
                .WithEntityMetadata(ShellOutputMiddleware.BuildShellEntityMetadata(result))
                .Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("powershell_script", ex, _logger, "script_path", script_path ?? "(null)");
        }
    }

    private async Task<ToolResult?> ValidateScriptForExecutionAsync(string script_path, CancellationToken cancellationToken) {
        if (string.IsNullOrWhiteSpace(script_path)) {
            var diag = BuildScriptPathEmptyDiagnostic();
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        // 检查文件扩展名
        if (!script_path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) {
            var extDiag = BuildInvalidScriptExtensionDiagnostic(script_path);
            return ToolResultBuilder.Error().WithText(extDiag.FormattedMessage).WithDiagnostic(extDiag).Build();
        }

        var fileResult = await _fileOperationService.ReadFileAsync(script_path, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!fileResult.Success) {
            var nfDiag = BuildScriptNotFoundDiagnostic(script_path);
            return ToolResultBuilder.Error().WithText(nfDiag.FormattedMessage).WithDiagnostic(nfDiag).Build();
        }

        var scriptRejection = PowerShellDeletionGuard.ScanScript(fileResult.Content, script_path);
        if (scriptRejection is not null) {
            var scriptDiag = ToolDiagnostic.Create("PowerShellScriptDeletionBlocked", scriptRejection,
                [new DiagnosticDetail("scriptPath", script_path)],
                ["改用 delete_path 工具；脚本中的删除范围无法静态核验。"]);
            return ToolResultBuilder.Error().WithText(scriptRejection).WithDiagnostic(scriptDiag).Build();
        }

        return null;
    }

    private static string BuildPowerShellScriptCommand(
        string script_path, string? arguments, bool? no_profile, string? execution_policy) {
        var psArgs = new StringBuilder();

        if (no_profile != false) {
            psArgs.Append("-NoProfile ");
        }

        if (!string.IsNullOrEmpty(execution_policy)) {
            psArgs.Append($"-ExecutionPolicy {execution_policy} ");
        }

        psArgs.Append($"-File \"{script_path}\"");

        if (!string.IsNullOrEmpty(arguments)) {
            psArgs.Append($" {arguments}");
        }

        return $"powershell.exe {psArgs}";
    }

    /// <summary>
    /// 获取PowerShell版本信息
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.PowershellVersion, "Get PowerShell version and runtime information", "execution", ConcurrencySafe = true)]
    public async Task<ToolResult> PowerShellVersionAsync(
        CancellationToken cancellationToken = default) {
        try {
            var gateResult = CheckGate(SystemActuatorKind.PowerShell);
            if (gateResult is not null) return gateResult;

            var command = "$PSVersionTable | ConvertTo-Json -Depth 2";

            var result = await _registry.Get(SystemActuatorKind.PowerShell).ExecuteAsync(
                command,
                10000,
                null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var response = new StringBuilder();
            response.AppendLine($"{ObjectSymbol.List.ToValue()} PowerShell Version Information");
            response.AppendLine();

            if (result.Success && !string.IsNullOrEmpty(result.Stdout)) {
                response.AppendLine(result.Stdout);
            } else {
                var simpleResult = await _registry.Get(SystemActuatorKind.PowerShell).ExecuteAsync(
                    "$PSVersionTable.PSVersion.ToString()",
                    10000,
                    null,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                if (simpleResult.Success) {
                    response.AppendLine($"PowerShell version: {simpleResult.Stdout}");
                } else {
                    response.AppendLine("Unable to get PowerShell version information");
                }
            }

            // 检查CLM状态
            var clmCheck = await CheckConstrainedLanguageModeAsync(cancellationToken).ConfigureAwait(false);
            response.AppendLine();
            response.AppendLine($"{ObjectSymbol.DiamondFilled.ToValue()} Constrained Language Mode (CLM):");
            response.AppendLine(clmCheck.IsConstrained ? "Enabled (restricted)" : "Disabled (full functionality)");

            if (!string.IsNullOrEmpty(clmCheck.Warning)) {
                response.AppendLine($"{StatusSymbol.Warning.ToValue()} {clmCheck.Warning}");
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("powershell_version", ex, _logger);
        }
    }

    /// <summary>
    /// 获取PowerShell执行策略
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.PowershellExecutionPolicy, "Get current PowerShell execution policy", "execution", ConcurrencySafe = true)]
    public async Task<ToolResult> PowerShellExecutionPolicyAsync(
        [McpToolParameter("Scope (e.g. Process, CurrentUser, LocalMachine)", Required = false)] string? scope = null,
        CancellationToken cancellationToken = default) {
        try {
            var gateResult = CheckGate(SystemActuatorKind.PowerShell);
            if (gateResult is not null) return gateResult;

            var command = string.IsNullOrEmpty(scope)
                ? "Get-ExecutionPolicy -List | Format-Table -AutoSize"
                : $"Get-ExecutionPolicy -Scope {scope}";

            var fullCommand = $"powershell.exe -NoProfile -Command \"{command}\"";

            var result = await _registry.Get(SystemActuatorKind.PowerShell).ExecuteAsync(
                fullCommand,
                10000,
                null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var response = new StringBuilder();
            response.AppendLine($"{ObjectSymbol.DiamondFilled.ToValue()} PowerShell Execution Policy");
            response.AppendLine();

            if (!string.IsNullOrEmpty(scope)) {
                response.AppendLine($"Scope: {scope}");
            }

            if (result.Success) {
                response.AppendLine(result.Stdout);
            } else {
                response.AppendLine($"Failed to get execution policy: {result.Stderr}");
            }

            response.AppendLine();
            response.AppendLine($"{ObjectSymbol.DiamondFilled.ToValue()} Notes:");
            response.AppendLine("  - Restricted: No scripts allowed");
            response.AppendLine("  - AllSigned: Only signed scripts allowed");
            response.AppendLine("  - RemoteSigned: Local scripts allowed, remote scripts must be signed");
            response.AppendLine("  - Unrestricted: All scripts allowed");
            response.AppendLine("  - Bypass: No restrictions");

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("powershell_execution_policy", ex, _logger, "scope", scope ?? "(default)");
        }
    }

    /// <summary>
    /// 设置PowerShell执行策略
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.PowershellSetExecutionPolicy, "Set PowerShell execution policy (requires administrator privileges)", "execution")]
    public async Task<ToolResult> PowerShellSetExecutionPolicyAsync(
        [McpToolParameter("Execution policy (e.g. RemoteSigned, Bypass, AllSigned)")] string policy,
        [McpToolParameter("Scope", Required = false, DefaultValue = "Process")] string? scope = null,
        [McpToolParameter("Force setting without confirmation prompt", Required = false, DefaultValue = "true")] bool? force = null,
        CancellationToken cancellationToken = default) {
        try {
            var gateResult = CheckGate(SystemActuatorKind.PowerShell);
            if (gateResult is not null) return gateResult;

            if (string.IsNullOrWhiteSpace(policy)) {
                var diag = BuildPolicyEmptyDiagnostic();
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }

            var validPolicies = new[] { "Restricted", "AllSigned", "RemoteSigned", "Unrestricted", "Bypass", "Undefined" };
            if (!validPolicies.Contains(policy, StringComparer.OrdinalIgnoreCase)) {
                var invDiag = BuildInvalidPolicyDiagnostic(policy, validPolicies);
                return ToolResultBuilder.Error()
                    .WithText(invDiag.FormattedMessage)
                    .WithDiagnostic(invDiag)
                    .Build();
            }

            var scopeParam = string.IsNullOrEmpty(scope) ? "Process" : scope;
            var forceParam = force != false ? "-Force" : "";

            var command = $"Set-ExecutionPolicy -ExecutionPolicy {policy} -Scope {scopeParam} {forceParam}";
            var fullCommand = $"powershell.exe -NoProfile -Command \"{command}\"";

            var result = await _registry.Get(SystemActuatorKind.PowerShell).ExecuteAsync(
                fullCommand,
                30000,
                null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.Success) {
                return ToolResultBuilder.Success()
                    .WithText($"{StatusSymbol.Tick.ToValue()} Execution policy set to '{policy}' (scope: {scopeParam})")
                    .Build();
            } else {
                var error = result.Stderr ?? "Unknown error";

                if (error.Contains("Access is denied") || error.Contains("权限")) {
                    error = $"{error}\n\n{StatusSymbol.Warning.ToValue()} Administrator privileges are required to change the execution policy for this scope.\nSuggestion: Use scope=\"Process\" to change the execution policy for the current process only.";
                }

                var setFailDiag = BuildSetExecutionPolicyFailedDiagnostic(policy, scopeParam, error);
                return ToolResultBuilder.Error().WithText(setFailDiag.FormattedMessage).WithDiagnostic(setFailDiag).Build();
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("powershell_set_execution_policy", ex, _logger, "policy", policy ?? "(null)", "scope", scope ?? "(default)");
        }
    }

    #region Diagnostic Builders

    internal static ToolDiagnostic BuildCommandEmptyDiagnostic() {
        return ToolDiagnostic.Create(
            reason: "PowerShellCommandEmpty",
            formattedMessage: "command cannot be empty",
            details:
            [
                new DiagnosticDetail("Field", "command"),
                new DiagnosticDetail("Requirement", "Non-empty command string"),
            ],
            suggestions:
            [
                "Provide a valid PowerShell command to execute.",
            ]);
    }

    internal static ToolDiagnostic BuildPermissionDeniedDiagnostic(
        PsSecurityResult permResult, string formattedMessage) {
        var behavior = permResult.Behavior == PermissionBehavior.Deny ? "Denied" : "Ask";
        return ToolDiagnostic.Create(
            reason: $"PowerShellPermission{behavior}",
            formattedMessage: formattedMessage,
            details:
            [
                new DiagnosticDetail("Behavior", behavior),
                new DiagnosticDetail("Message", permResult.Message ?? "(empty)"),
                new DiagnosticDetail("Suggestions", permResult.Suggestions ?? "(empty)"),
            ],
            suggestions:
            [
                "Review the permission policy configuration.",
                "Adjust the command to comply with permission rules.",
            ]);
    }

    internal static ToolDiagnostic BuildDestructiveCommandDiagnostic(
        string command, string psWarning, string formattedMessage) {
        return ToolDiagnostic.Create(
            reason: "PowerShellDestructiveCommand",
            formattedMessage: formattedMessage,
            details:
            [
                new DiagnosticDetail("Command", command),
                new DiagnosticDetail("Warning", psWarning),
            ],
            suggestions:
            [
                "If you are sure you want to execute this command, re-invoke and confirm you understand the risks.",
                "Consider using a less destructive alternative.",
            ]);
    }

    internal static ToolDiagnostic BuildScriptPathEmptyDiagnostic() {
        return ToolDiagnostic.Create(
            reason: "PowerShellScriptPathEmpty",
            formattedMessage: "script_path cannot be empty",
            details:
            [
                new DiagnosticDetail("Field", "script_path"),
                new DiagnosticDetail("Requirement", "Non-empty script file path"),
            ],
            suggestions:
            [
                "Provide a valid .ps1 script file path.",
            ]);
    }

    /// <summary>扫描 <c>powershell -File</c> 指向的脚本内容；无法读取或命中删除指令时拒绝执行。</summary>
    private async Task<ToolResult?> ScanPowerShellFileScriptAsync(
        string command, string workDir, CancellationToken cancellationToken) {
        var scriptPath = PowerShellDeletionGuard.FindScriptPath(CommandLine.From(command));
        if (scriptPath is null) return null;

        var resolvedPath = ResolvePowerShellScriptPath(scriptPath, workDir);
        var fileResult = await _fileOperationService
            .ReadFileAsync(resolvedPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!fileResult.Success) {
            var message = $"⛔ PowerShell -File 脚本无法读取，拒绝执行：{resolvedPath}";
            var diagnostic = ToolDiagnostic.Create("PowerShellFileScriptUnreadable", message,
                [new DiagnosticDetail("scriptPath", resolvedPath)],
                ["改用 delete_path；-File 脚本必须可读且通过删除指令静态扫描。"]);
            return ToolResultBuilder.Error().WithText(message).WithDiagnostic(diagnostic).Build();
        }

        var rejection = PowerShellDeletionGuard.ScanScript(fileResult.Content, resolvedPath);
        if (rejection is null) return null;

        var scriptDiagnostic = ToolDiagnostic.Create("PowerShellScriptDeletionBlocked", rejection,
            [new DiagnosticDetail("scriptPath", resolvedPath)],
            ["改用 delete_path 工具；脚本中的删除范围无法静态核验。"]);
        return ToolResultBuilder.Error().WithText(rejection).WithDiagnostic(scriptDiagnostic).Build();
    }

    private static string ResolvePowerShellScriptPath(string scriptPath, string workDir) =>
        Path.IsPathRooted(scriptPath) ? scriptPath : Path.Combine(workDir, scriptPath);

    internal static ToolDiagnostic BuildInvalidScriptExtensionDiagnostic(string scriptPath) {
        return ToolDiagnostic.Create(
            reason: "PowerShellInvalidScriptExtension",
            formattedMessage: "File must be a .ps1 PowerShell script",
            details:
            [
                new DiagnosticDetail("ProvidedPath", scriptPath),
                new DiagnosticDetail("RequiredExtension", ".ps1"),
            ],
            suggestions:
            [
                "Ensure the file has a .ps1 extension.",
            ]);
    }

    internal static ToolDiagnostic BuildScriptNotFoundDiagnostic(string scriptPath) {
        return ToolDiagnostic.Create(
            reason: "PowerShellScriptNotFound",
            formattedMessage: $"Script file does not exist: {scriptPath}",
            details:
            [
                new DiagnosticDetail("ScriptPath", scriptPath),
            ],
            suggestions:
            [
                "Verify the file path is correct.",
                "Ensure the script file exists at the specified location.",
            ]);
    }

    internal static ToolDiagnostic BuildScriptInterruptedDiagnostic(
        string scriptPath, string stderr) {
        return ToolDiagnostic.Create(
            reason: "PowerShellScriptInterrupted",
            formattedMessage: stderr,
            details:
            [
                new DiagnosticDetail("ScriptPath", scriptPath),
                new DiagnosticDetail("Stderr", stderr),
            ],
            suggestions:
            [
                "Check if the script was terminated by a signal or timeout.",
                "Review the script for infinite loops or blocking operations.",
            ]);
    }

    internal static ToolDiagnostic BuildScriptFailedDiagnostic(
        string scriptPath, string output) {
        return ToolDiagnostic.Create(
            reason: "PowerShellScriptFailed",
            formattedMessage: output,
            details:
            [
                new DiagnosticDetail("ScriptPath", scriptPath),
                new DiagnosticDetail("Output", output),
            ],
            suggestions:
            [
                "Review the script output for error details.",
                "Check the script syntax and runtime errors.",
            ]);
    }

    internal static ToolDiagnostic BuildPolicyEmptyDiagnostic() {
        return ToolDiagnostic.Create(
            reason: "PowerShellPolicyEmpty",
            formattedMessage: "policy cannot be empty",
            details:
            [
                new DiagnosticDetail("Field", "policy"),
                new DiagnosticDetail("ValidValues", "Restricted, AllSigned, RemoteSigned, Unrestricted, Bypass, Undefined"),
            ],
            suggestions:
            [
                "Provide a valid execution policy name.",
            ]);
    }

    internal static ToolDiagnostic BuildInvalidPolicyDiagnostic(
        string policy, string[] validPolicies) {
        return ToolDiagnostic.Create(
            reason: "PowerShellInvalidPolicy",
            formattedMessage: $"Invalid execution policy: {policy}. Valid values: {string.Join(", ", validPolicies)}",
            details:
            [
                new DiagnosticDetail("ProvidedPolicy", policy),
                new DiagnosticDetail("ValidValues", string.Join(", ", validPolicies)),
            ],
            suggestions:
            [
                "Choose one of the valid execution policy values.",
            ]);
    }

    internal static ToolDiagnostic BuildSetExecutionPolicyFailedDiagnostic(
        string policy, string scope, string error) {
        return ToolDiagnostic.Create(
            reason: "PowerShellSetExecutionPolicyFailed",
            formattedMessage: error,
            details:
            [
                new DiagnosticDetail("Policy", policy),
                new DiagnosticDetail("Scope", scope),
                new DiagnosticDetail("Error", error),
            ],
            suggestions:
            [
                "Use scope=\"Process\" to change the execution policy for the current process only.",
                "Run as administrator for system-wide scope changes.",
            ]);
    }

    #endregion

    private void RecordPsmetrics(string operation, string result)
        => ToolTelemetryHelper.RecordToolCount(_telemetryService, "powershell.handler.count", operation, result);

    /// <summary>
    /// 构建 PS 权限拒绝/询问的警告消息 — 提取自 PowerShellAsync,消除嵌套 if
    /// </summary>
    private static string BuildPsPermissionWarning(PermissionBehavior behavior, string? message, string? suggestions) {
        var permWarning = new StringBuilder();
        permWarning.AppendLine($"{StatusSymbol.Warning.ToValue()} {(behavior == PermissionBehavior.Deny ? "Operation denied" : "User approval required")}");
        permWarning.AppendLine();
        if (!string.IsNullOrEmpty(message)) permWarning.AppendLine(message);
        if (!string.IsNullOrEmpty(suggestions)) { permWarning.AppendLine(); permWarning.AppendLine(suggestions); }
        return permWarning.ToString();
    }

    private async Task<ConstrainedLanguageModeCheck> CheckConstrainedLanguageModeAsync(CancellationToken cancellationToken) {
        try {
            var command = "$ExecutionContext.SessionState.LanguageMode";
            var fullCommand = $"powershell.exe -NoProfile -Command \"{command}\"";

            var result = await _registry.Get(SystemActuatorKind.PowerShell).ExecuteAsync(
                fullCommand,
                5000,
                null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.Success && result.Stdout?.Contains("ConstrainedLanguage") == true) {
                return new ConstrainedLanguageModeCheck {
                    IsConstrained = true,
                    Warning = "Currently in constrained language mode. Some PowerShell features (e.g. .NET type access) may be restricted."
                };
            }

            return new ConstrainedLanguageModeCheck { IsConstrained = false };
        } catch {
            return new ConstrainedLanguageModeCheck { IsConstrained = false };
        }
    }

    private record ConstrainedLanguageModeCheck {
        /// <summary>获取是否处于约束语言模式。</summary>
        public bool IsConstrained { get; init; }
        /// <summary>获取警告信息。</summary>
        public string? Warning { get; init; }
    }
}