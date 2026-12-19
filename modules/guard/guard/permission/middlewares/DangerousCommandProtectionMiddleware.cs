
namespace Core.Permission;

/// <summary>
/// 危险命令保护中间件 — 替代 AutoSafetyMiddleware 中的危险命令检查
/// 使用 ICommandRiskHandler 映射表对各种 CommandRisk 提供细粒度的拦截策略
/// Auto/Default 模式: 根据风险类型返回拒绝+引导消息
/// Ask 模式: 返回待确认，附带风险说明和建议
/// Plan 模式: 拒绝所有危险命令
/// 同时支持 IDeleteOperationDetector 检测非 Shell 工具的删除操作（如 file_delete）
/// </summary>
public sealed partial class DangerousCommandProtectionMiddleware : ServiceEntity, IPermissionMiddleware {
    private readonly ICommandDangerClassifier? _dangerClassifier;
    private readonly IBashAstRiskEscalator? _astEscalator;

    private readonly FrozenDictionary<CommandRisk, ICommandRiskHandler> _riskHandlers;
    private readonly IReadOnlyList<IDeleteOperationDetector> _deleteDetectors;
    private readonly IRealPathResolver? _realPathResolver;
    private readonly ICommandExecutionAuditor? _auditor;
    private readonly PathCaseSensitiveGuard _caseGuard = new();
    private readonly ILogger<DangerousCommandProtectionMiddleware>? _logger;
    private readonly PermissionDecisionMatrix _decisionMatrix;

    /// <inheritdoc />

    /// <inheritdoc />

    /// <summary>
    /// 创建 DangerousCommandProtectionMiddleware
    /// </summary>
    public DangerousCommandProtectionMiddleware(
        IEnumerable<ICommandRiskHandler>? riskHandlers = null,
        IEnumerable<IDeleteOperationDetector>? deleteDetectors = null,
        ICommandDangerClassifier? dangerClassifier = null,
        IRealPathResolver? realPathResolver = null,
        ICommandExecutionAuditor? auditor = null,
        ILogger<DangerousCommandProtectionMiddleware>? logger = null,
        IBashAstRiskEscalator? astEscalator = null,
        PermissionDecisionMatrix? decisionMatrix = null) {
        _dangerClassifier = dangerClassifier;
        _riskHandlers = (riskHandlers ?? []).ToFrozenDictionary(h => h.RiskType);
        _deleteDetectors = (deleteDetectors ?? []).ToList();
        _realPathResolver = realPathResolver;
        _auditor = auditor;
        _logger = logger;
        _astEscalator = astEscalator;
        _decisionMatrix = decisionMatrix ?? PermissionDecisionMatrix.Default;
    }

    /// <inheritdoc />

    public async Task InvokeAsync(PermissionCheckContext context, MiddlewareDelegate<PermissionCheckContext> next, CancellationToken ct) {
        using var modeScope = PermissionModeScope.Enter(context.CurrentMode);
        var trace = context.PermissionDecisionTrace;

        trace.Add("mode-precheck");
        if (await TryHandleModePrechecksAsync(context, next, ct).ConfigureAwait(false)) return;

        trace.Add("bypass-redline");
        if (context.CurrentMode == PermissionMode.Bypass &&
            await TryHandleBypassDelegationAsync(context, next, ct).ConfigureAwait(false)) return;

        trace.Add("non-shell-delete");
        if (await TryHandleNonShellOperationAsync(context).ConfigureAwait(false)) return;

        trace.Add("shell-command-detect");
        if (!TryGetShellCommand(context, out var command)) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        var (riskContext, dangerResult) = DetectRisks(context.ToolName, command);
        dangerResult = DowngradeRobocopyCleanup(command, dangerResult);
        if (riskContext is null || riskContext.Risks.Count == 0) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        trace.Add("path-case-guard");
        if (IsPathCaseBlocked(context, riskContext, command)) return;

        trace.Add("risk-dispatch");
        await HandleRisks(context, riskContext, dangerResult).ConfigureAwait(false);
    }

    private async Task<bool> TryHandleModePrechecksAsync(PermissionCheckContext context, MiddlewareDelegate<PermissionCheckContext> next, CancellationToken ct) {
        // 未知模式 fail-closed：不允许未来枚举值落入后续管道被静默放行。
        if (!_decisionMatrix.IsKnownMode(context.CurrentMode)) {
            var modeKey = PermissionDecisionMatrix.ModeKey(context.CurrentMode);
            context.PermissionDecisionTrace.Add($"mode-precheck:unknown-mode:{modeKey}:deny");
            Diag.WriteLine($"[PERMISSION-MATRIX] 未知权限模式 {modeKey}，fail-closed -> deny");
            _logger?.LogError("未知权限模式 {Mode}，已 fail-closed 拒绝工具调用 {Tool}", modeKey, context.ToolName);
            context.Result = ToolPermissionCheckResult.Rejected(
                $"权限模式未定义（{modeKey}），已安全拒绝。请检查权限模式配置。");
            return true;
        }

        // 预览只读：任何模式都放行，否则用户连「会删什么」都看不到。
        if (IsDeletePathPreview(context)) {
            context.PermissionDecisionTrace.Add("mode-precheck:delete-preview:allow");
            if (_auditor is not null) {
                await _auditor.Record(new CommandExecutionAuditEntry(
                    DateTimeOffset.UtcNow, context.ToolName, CommandDangerLevel.LightValidation,
                    context.CurrentMode, "DeletePreview", "delete_path 预览放行（未执行删除）")).ConfigureAwait(false);
            }
            await next(context, ct).ConfigureAwait(false);
            return true;
        }
        // 无人值守（Unattended）：删除不再由本中间件一刀切拒绝，Bypass 在下一预检 bypass-redline 处理。
        if (context.CurrentMode == PermissionMode.Unattended) {
            context.PermissionDecisionTrace.Add("mode-precheck:unattended:delegate");
            if (_auditor is not null) {
                await _auditor.Record(new CommandExecutionAuditEntry(
                    DateTimeOffset.UtcNow, context.ToolName, CommandDangerLevel.LightValidation,
                    context.CurrentMode, "UnattendedDelegated",
                    "删除交由下层主管审核/硬闸处理")).ConfigureAwait(false);
            }
            await next(context, ct).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    private async Task<bool> TryHandleBypassDelegationAsync(PermissionCheckContext context, MiddlewareDelegate<PermissionCheckContext> next, CancellationToken ct) {
        if (TryRejectDangerousInBypass(context)) {
            context.PermissionDecisionTrace.Add("bypass-redline:dangerous:deny");
            return true;
        }
        context.PermissionDecisionTrace.Add("bypass-redline:non-dangerous:delegate");
        if (_auditor is not null) {
            await _auditor.Record(new CommandExecutionAuditEntry(
                DateTimeOffset.UtcNow, context.ToolName, CommandDangerLevel.LightValidation,
                context.CurrentMode, "Bypassed",
                "删除交由下层主管审核/硬闸处理")).ConfigureAwait(false);
        }
        await next(context, ct).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> TryHandleNonShellOperationAsync(PermissionCheckContext context) {
        var deleteInfo = DetectDeleteOperation(context);
        if (deleteInfo is not null) {
            await HandleDeleteOperationAsync(context, deleteInfo).ConfigureAwait(false);
            return true;
        }
        if (context.CurrentMode == PermissionMode.Auto &&
            context.IsWriteOperation(context.ToolName) &&
            context.Arguments != null &&
            context.Arguments.TryGetValue("path", out var pathEl) &&
            pathEl.ValueKind == JsonValueKind.String) {
            var path = pathEl.GetString();
            if (path is not null && PermissionCheckContext.IsSensitivePath(path, context.Config.SensitivePathPatterns)) {
                context.Result = ToolPermissionCheckResult.PendingConfirmation(
                    $"工具 '{context.ToolName}' 尝试写入敏感路径 '{path}'，是否批准？");
                return true;
            }
        }
        return false;
    }

    private static bool TryGetShellCommand(PermissionCheckContext context, out string command) {
        command = string.Empty;
        if (!context.IsShellOperation(context.ToolName)) return false;
        if (context.Arguments is null || !context.Arguments.TryGetValue("command", out var cmdEl) || cmdEl.ValueKind != JsonValueKind.String) return false;
        var value = cmdEl.GetString();
        if (value is null) return false;
        command = value;
        return true;
    }

    private static DangerClassificationResult? DowngradeRobocopyCleanup(string command, DangerClassificationResult? dangerResult) {
        if (dangerResult is { Level: CommandDangerLevel.Dangerous } dr &&
            RobocopyMirrorGuard.IsRobocopyMirrorRetainedNameCleanup(command)) {
            return new DangerClassificationResult(CommandDangerLevel.Execution, dr.RiskType, dr.Details);
        }
        return dangerResult;
    }

    private bool IsPathCaseBlocked(PermissionCheckContext context, CommandRiskContext riskContext, string command) {
        if (_realPathResolver is null ||
            (!riskContext.Risks.Contains(CommandRisk.FileDeletion) && !riskContext.Risks.Contains(CommandRisk.DirectoryDeletion)))
            return false;
        var shellCmd = riskContext.ShellCommand ?? ShellCommand.Parse(command);
        var guardResult = _caseGuard.Check(shellCmd, _realPathResolver);
        if (!guardResult.Blocked) return false;
        context.Result = ToolPermissionCheckResult.Rejected(guardResult.Reason ?? "路径大小写与文件系统不一致");
        return true;
    }

    /// <summary>
    /// Bypass 模式下检查 Dangerous 级命令并拒绝 — 安全红线，防止 rm -rf / 等操作穿透
    /// 仅检查 Shell 工具的 Dangerous 级命令，非 Shell 工具的删除操作在 Bypass 下放行
    /// </summary>
    /// <returns>true 表示已拒绝（应短路返回），false 表示放行（应调用 next）</returns>

    private bool TryRejectDangerousInBypass(PermissionCheckContext context) {
        if (!context.IsShellOperation(context.ToolName))
            return false;

        if (context.Arguments is null ||
            !context.Arguments.TryGetValue("command", out var cmdEl) ||
            cmdEl.ValueKind != JsonValueKind.String)
            return false;

        var command = cmdEl.GetString();
        if (command is null) return false;

        // 优先使用统一危险分类器
        if (_dangerClassifier is not null) {
            var result = _dangerClassifier.Classify(command);
            if (result.Level == CommandDangerLevel.Dangerous) {
                context.Result = ToolPermissionCheckResult.Rejected("此操作被禁止");
                return true;
            }
            return false;
        }

        // 回退：无分类器时用配置模式检测
        if (PermissionCheckContext.IsDangerousCommand(command, _dangerousCommandPatterns)) {
            context.Result = ToolPermissionCheckResult.Rejected("此操作被禁止");
            return true;
        }

        return false;
    }



    /// <summary>检测非 Shell 工具的删除操作
    /// </summary>
    private DeleteOperationInfo? DetectDeleteOperation(PermissionCheckContext context) {
        for (var i = 0; i < _deleteDetectors.Count; i++) {
            if (_deleteDetectors[i].TryDetect(context.ToolName, context.Arguments, out var info))
                return info;
        }

        return null;
    }

    /// <summary>
    /// 是否为 delete_path 的只读预览（dry_run=true）—— 枚举与计量，不删除任何目标。
    /// </summary>
    private static bool IsDeletePathPreview(PermissionCheckContext context) =>
        PermissionCheckContext.IsDeletePathPreview(context.ToolName, context.Arguments);

    /// <summary>
    /// 处理删除操作 — 复用 FileDeletionRiskHandler 的消息构建逻辑
    /// <para>Unattended/Bypass 在 InvokeAsync 顶部已委托下层；本方法只处理 Auto/Ask/Plan，Unattended 分支仅作 fail-closed 防御。</para>
    /// </summary>
    private async ValueTask HandleDeleteOperationAsync(PermissionCheckContext context, DeleteOperationInfo deleteInfo) {
        var handler = _riskHandlers.GetValueOrDefault(CommandRisk.FileDeletion);
        var riskContext = new CommandRiskContext {
            ToolName = context.ToolName,
            Risks = [CommandRisk.FileDeletion],
            Details = deleteInfo.SourceDescription
        };

        // 补充路径信息
        if (deleteInfo.TargetPath is not null) {
            riskContext = riskContext with {
                ShellCommand = ShellCommand.Parse($"rm {deleteInfo.TargetPath}")
            };
        }

        var modeKey = PermissionDecisionMatrix.ModeKey(context.CurrentMode);
        if (!_decisionMatrix.TryGetDeleteDecision(context.CurrentMode, out var decision)) {
            context.PermissionDecisionTrace.Add($"delete-flow:{modeKey}:fail-closed-deny");
            Diag.WriteLine($"[PERMISSION-MATRIX] 删除流程缺少模式 {modeKey} 的决策，fail-closed -> deny");
            context.Result = ToolPermissionCheckResult.Rejected(
                $"权限决策矩阵未覆盖权限模式（{modeKey}），已安全拒绝删除。");
            await RecordAuditAsync(context, CommandDangerLevel.Execution, riskContext, decision.AuditResult).ConfigureAwait(false);
            return;
        }

        context.PermissionDecisionTrace.Add($"delete-flow:{modeKey}:{PermissionDecisionMatrix.ActionKey(decision.Action)}");
        await ApplyDeleteDecisionAsync(context, deleteInfo, riskContext, handler, decision, modeKey).ConfigureAwait(false);
    }

    private async ValueTask ApplyDeleteDecisionAsync(
        PermissionCheckContext context,
        DeleteOperationInfo deleteInfo,
        CommandRiskContext riskContext,
        ICommandRiskHandler? handler,
        PermissionMatrixDecision decision,
        string modeKey) {
        switch (decision.Action) {
            case PermissionDecisionAction.Ask: {
                var confirmation = handler is not null
                    ? handler.BuildConfirmationMessage(riskContext)
                    : $"工具 '{context.ToolName}' 请求删除文件（{deleteInfo.SourceDescription}）。建议改用 delete_path（默认移入 .jcc/trash，保留 7 天，可恢复）。是否允许删除？";
                context.Result = ToolPermissionCheckResult.PendingConfirmation(confirmation);
                await RecordAuditAsync(context, CommandDangerLevel.Execution, riskContext, decision.AuditResult).ConfigureAwait(false);
                break;
            }

            case PermissionDecisionAction.Deny:
                context.Result = ToolPermissionCheckResult.Rejected(
                    BuildDeleteRejectionMessage(context, deleteInfo, riskContext, handler, modeKey));
                await RecordAuditAsync(context, CommandDangerLevel.Execution, riskContext, decision.AuditResult).ConfigureAwait(false);
                break;

            case PermissionDecisionAction.Allow:
            case PermissionDecisionAction.AuditOnly:
                await RecordAuditAsync(context, CommandDangerLevel.Execution, riskContext, decision.AuditResult).ConfigureAwait(false);
                break;

            default:
                context.PermissionDecisionTrace.Add($"delete-flow:{modeKey}:fail-closed-unknown-action");
                context.Result = ToolPermissionCheckResult.Rejected(
                    $"权限决策动作未定义（{decision.Action}），已安全拒绝删除。");
                await RecordAuditAsync(context, CommandDangerLevel.Execution, riskContext, PermissionMatrixDecision.FailClosed.AuditResult).ConfigureAwait(false);
                break;
        }
    }

    private string BuildDeleteRejectionMessage(
        PermissionCheckContext context,
        DeleteOperationInfo deleteInfo,
        CommandRiskContext riskContext,
        ICommandRiskHandler? handler,
        string modeKey) {
        if (context.CurrentMode == PermissionMode.Plan) {
            return $"Plan 模式下禁止文件删除操作（{deleteInfo.SourceDescription}）。请改用 delete_path 软删除（默认 .jcc/trash）。";
        }
        if (context.CurrentMode is PermissionMode.Unattended or PermissionMode.Bypass) {
            // 防御分支：真实路径在 InvokeAsync 顶部已委托工具层主管审核/硬闸。
            // 若该分支可达，说明委托链被改动，必须 fail-closed，不能恢复成“无人值守一刀切拒绝”。
            _logger?.LogError("无人值守删除不应到达 HandleDeleteOperationAsync: mode={Mode} tool={Tool}", modeKey, context.ToolName);
            return "内部删除委托未生效，已拒绝执行。请检查权限管道顺序，结构化删除应由工具层主管审核。";
        }
        return handler is not null
            ? handler.BuildRejectionMessage(riskContext)
            : $"文件删除操作已被阻止（{deleteInfo.SourceDescription}）。请使用 Shell 工具将文件移动到 {TrashDirectoryCatalog.Name}/ 目录";
    }

    /// <summary>
    /// 分类器判定 + AST 兜底：分类器按词法判 Safe 时，再看一眼命令是不是被构造过。
    /// <para>
    /// 只在分类器认为安全时补这一层 —— 已经判成 Execution/Dangerous 的命令不需要更严的结论，
    /// 而每条命令都跑一次 tree-sitter 解析没必要（判危险的成本早就付过了）。
    /// </para>
    /// </summary>
    private DangerClassificationResult ClassifyWithAstBackstop(ICommandDangerClassifier classifier, string command) {
        var dangerResult = classifier.Classify(command);
        if (dangerResult.RequiresIntervention || _astEscalator is null)
            return dangerResult;

        return _astEscalator.TryEscalate(command, out var escalated) && escalated is not null
            ? escalated
            : dangerResult;
    }

    /// <summary>
    /// 检测 Shell 命令的风险 — 优先使用 ICommandDangerClassifier（统一分级），回退到 IDestructiveCommandDetector
    /// </summary>
    private (CommandRiskContext? Context, DangerClassificationResult? DangerResult) DetectRisks(string toolName, string command) {
        // 优先使用统一危险分类器
        if (_dangerClassifier is not null) {
            var dangerResult = ClassifyWithAstBackstop(_dangerClassifier, command);
            if (dangerResult.RequiresIntervention) {
                var shellCommand = ShellCommand.Parse(command);
                var riskContext = new CommandRiskContext {
                    ToolName = toolName,
                    ShellCommand = shellCommand,
                    Risks = [dangerResult.RiskType],
                    Details = dangerResult.Details
                };
                return (riskContext, dangerResult);
            }
            return (null, null);
        }

        // 降级检测 — 无检测器时使用配置中的危险命令模式
        if (PermissionCheckContext.IsDangerousCommand(command, _dangerousCommandPatterns)) {
            var riskContext = new CommandRiskContext {
                ToolName = toolName,
                Risks = [CommandRisk.DataModification],
                Details = "配置模式检测到危险命令"
            };
            var dangerResult = new DangerClassificationResult(CommandDangerLevel.Dangerous, CommandRisk.DataModification, "配置模式检测到危险命令");
            return (riskContext, dangerResult);
        }

        return (null, null);
    }

    /// <summary>
    /// 降级检测用的危险命令模式 — 从 PermissionConfig 获取
    /// </summary>
    private static readonly List<DangerousCommandPattern> _dangerousCommandPatterns = PermissionConfig.CreateDefault().DangerousCommandPatterns;

    /// <summary>
    /// 处理检测到的风险 — 根据 CommandDangerLevel 做决策
    /// Dangerous: 任何模式下都直接拒绝不提示
    /// Execution（红灯ask/不可撤回）: Auto拒绝/Ask确认/Plan拒绝
    /// LightValidation（绿灯ask/可撤回）: Auto拒绝/Ask确认/Plan放行(只读性质)
    /// </summary>
    private async ValueTask HandleRisks(PermissionCheckContext context, CommandRiskContext riskContext, DangerClassificationResult? dangerResult) {
        // 按优先级选择最关键的风险
        var primaryRisk = SelectPrimaryRisk(riskContext.Risks);
        var handler = primaryRisk is not null ? _riskHandlers.GetValueOrDefault(primaryRisk.Value) : null;

        // 获取危险等级：优先使用 dangerResult，否则从 CommandRisk 推断
        var level = dangerResult?.Level ?? DangerousCommandCatalog.InferLevel(primaryRisk ?? CommandRisk.None);
        var modeKey = PermissionDecisionMatrix.ModeKey(context.CurrentMode);
        var levelKey = PermissionDecisionMatrix.LevelKey(level);

        if (!_decisionMatrix.TryGetRiskDecision(context.CurrentMode, level, out var decision)) {
            context.PermissionDecisionTrace.Add($"risk-dispatch:{modeKey}:{levelKey}:fail-closed-deny");
            Diag.WriteLine($"[PERMISSION-MATRIX] 未命中矩阵 mode={modeKey} level={levelKey}，fail-closed -> deny");
            _logger?.LogError("权限决策矩阵未覆盖 mode={Mode} level={Level}，已 fail-closed 拒绝", modeKey, levelKey);
            context.Result = ToolPermissionCheckResult.Rejected(
                $"权限决策矩阵未覆盖当前模式或危险等级（{modeKey} × {levelKey}），已安全拒绝。");
            await RecordAuditAsync(context, level, riskContext, decision.AuditResult).ConfigureAwait(false);
            return;
        }

        var actionKey = PermissionDecisionMatrix.ActionKey(decision.Action);
        context.PermissionDecisionTrace.Add($"risk-dispatch:{modeKey}:{levelKey}:{actionKey}");
        Diag.WriteLine($"[PERMISSION-MATRIX] mode={modeKey} level={levelKey} -> {actionKey} ({decision.AuditResult})");
        await ApplyRiskDecisionAsync(context, riskContext, handler, level, decision, modeKey, levelKey).ConfigureAwait(false);
    }

    private async ValueTask ApplyRiskDecisionAsync(
        PermissionCheckContext context,
        CommandRiskContext riskContext,
        ICommandRiskHandler? handler,
        CommandDangerLevel level,
        PermissionMatrixDecision decision,
        string modeKey,
        string levelKey) {
        switch (decision.Action) {
            case PermissionDecisionAction.Deny:
                context.Result = ToolPermissionCheckResult.Rejected(
                    BuildRiskRejectionMessage(context, riskContext, handler, level));
                await RecordAuditAsync(context, level, riskContext, decision.AuditResult).ConfigureAwait(false);
                break;

            case PermissionDecisionAction.Ask:
                await HandleAskModeAsync(context, level, riskContext, handler, decision.AuditResult).ConfigureAwait(false);
                break;

            case PermissionDecisionAction.Allow:
                await RecordAuditAsync(context, level, riskContext, decision.AuditResult).ConfigureAwait(false);
                break;

            case PermissionDecisionAction.AuditOnly:
                // 无人值守模式：红灯/绿灯/黄灯自动执行+审计日志，黑灯已由矩阵拒绝（ADR 0012）
                _logger?.LogInformation(
                    "无人值守模式自动执行: {Level} {Tool} ({Details})",
                    level, context.ToolName, riskContext.Details);
                await RecordAuditAsync(context, level, riskContext, decision.AuditResult).ConfigureAwait(false);
                break;

            default:
                context.PermissionDecisionTrace.Add($"risk-dispatch:{modeKey}:{levelKey}:fail-closed-unknown-action");
                Diag.WriteLine($"[PERMISSION-MATRIX] 未定义动作 {decision.Action}，fail-closed -> deny");
                context.Result = ToolPermissionCheckResult.Rejected(
                    $"权限决策动作未定义（{decision.Action}），已安全拒绝。");
                await RecordAuditAsync(context, level, riskContext, PermissionMatrixDecision.FailClosed.AuditResult).ConfigureAwait(false);
                break;
        }
    }

    private static string BuildRiskRejectionMessage(
        PermissionCheckContext context,
        CommandRiskContext riskContext,
        ICommandRiskHandler? handler,
        CommandDangerLevel level) {
        if (level == CommandDangerLevel.Dangerous)
            return "此操作被禁止";
        if (context.CurrentMode == PermissionMode.Plan)
            return $"Plan 模式下禁止不可撤回操作（{riskContext.Details}）";
        return handler is not null
            ? handler.BuildRejectionMessage(riskContext)
            : $"危险操作已被阻止（{riskContext.Details}）。如确需执行请切换到 Ask 模式确认";
    }

    private async ValueTask HandleAskModeAsync(
        PermissionCheckContext context,
        CommandDangerLevel level,
        CommandRiskContext riskContext,
        ICommandRiskHandler? handler,
        string auditResult) {
        // Unknown（黄灯ask/未知）/ LightValidation（绿灯ask/可撤回）/ Execution（红灯ask/不可撤回）都需确认
        // 颜色区分由 IPermissionConfirmationHandler 根据 DangerLevel 实现
        var levelTag = level switch {
            CommandDangerLevel.Unknown => "[黄灯ask]",
            CommandDangerLevel.LightValidation => "[绿灯ask]",
            _ => "[红灯ask]"
        };
        var confirmation = handler is not null
            ? $"{levelTag} {handler.BuildConfirmationMessage(riskContext)}"
            : $"{levelTag} 工具 '{context.ToolName}' 请求执行操作（{riskContext.Details}）。是否批准？";
        context.Result = ToolPermissionCheckResult.PendingConfirmation(confirmation);
        await RecordAuditAsync(context, level, riskContext, auditResult).ConfigureAwait(false);
    }

    /// <summary>
    /// 选择最高优先级的风险 — 委托给 <see cref="DangerousCommandCatalog.SelectPrimaryRisk"/> 唯一数据源。
    /// <para>空列表返回 null(无风险);非空委托 catalog 统一优先级。</para>
    /// </summary>
    private static CommandRisk? SelectPrimaryRisk(IReadOnlyList<CommandRisk> risks) {
        if (risks.Count == 0)
            return null;
        return DangerousCommandCatalog.SelectPrimaryRisk(risks);
    }

    /// <summary>
    /// 记录审计日志 — 全权限模式消费(B4 审计层接线)
    /// <para>auditor 为 null 时无操作(DI 未注入场景兼容)</para>
    /// </summary>
    private async ValueTask RecordAuditAsync(
        PermissionCheckContext context, CommandDangerLevel level,
        CommandRiskContext riskContext, string result) {
        if (_auditor is null) return;
        await _auditor.Record(new CommandExecutionAuditEntry(
            DateTimeOffset.UtcNow,
            riskContext.ShellCommand?.ToString() ?? context.ToolName,
            level,
            context.CurrentMode,
            result,
            riskContext.Details)).ConfigureAwait(false);
    }
}