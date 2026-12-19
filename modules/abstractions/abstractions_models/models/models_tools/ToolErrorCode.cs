namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具错误码枚举 — 精确标识每个错误场景，方便 AI 和日志系统精确匹配。
/// 格式：前缀_编号，前缀对应 ToolErrorType 的缩写，编号区分同一类型下的不同子场景。
/// </summary>
public enum ToolErrorCode {
    // === parameter_missing (PM) ===
    [EnumValue("PM001")] ParameterMissingRequired,
    [EnumValue("PM002")] ParameterMissingOptionalButRequired,

    // === schema_validation (SV) ===
    [EnumValue("SV001")] SchemaValidationTypeMismatch,
    [EnumValue("SV002")] SchemaValidationOutOfRange,
    [EnumValue("SV003")] SchemaValidationUnknownField,
    [EnumValue("SV004")] SchemaValidationFormatError,
    // 时长参数单位防错门卫（ADR 0216）：超阈值要求二阶段确认，非权限拒绝。
    [EnumValue("SV005")] DurationConfirmRequired,

    // === permission_denied (PD) ===
    [EnumValue("PD001")] PermissionDeniedByPolicy,
    [EnumValue("PD002")] PermissionDeniedByUser,
    [EnumValue("PD00B")] PermissionDeniedByAgentRestriction,
    [EnumValue("PD003")] PermissionDeniedByRemotePolicy,
    [EnumValue("PD004")] PermissionDeniedByFeatureFlag,
    [EnumValue("PD005")] PermissionDeniedByHook,

    // === permission_required (PR) ===
    [EnumValue("PR001")] PermissionRequiredNoHandler,
    [EnumValue("PR002")] PermissionRequiredPendingConfirmation,

    // === tool_not_found (TNF) ===
    [EnumValue("TNF001")] ToolNotFoundInRegistry,
    [EnumValue("TNF002")] HandlerNotFoundInContext,

    // === execution_failed (EF) ===
    [EnumValue("EF001")] ExecutionFailedException,
    [EnumValue("EF002")] ExecutionFailedTimeout,
    [EnumValue("EF003")] ExecutionFailedNoResult,
    [EnumValue("EF004")] ExecutionFailedGatewayUnavailable,
    // 上游瞬态故障（传输层失败 / 5xx / 单次请求超时）—— 托管层可重试（DSG064）。
    [EnumValue("EF005")] UpstreamTransient,
    // 上游限流（429 或带限流特征的 403）—— 托管层可重试（DSG064）。
    [EnumValue("EF006")] UpstreamRateLimited,

    // === cancelled (CNL) ===
    [EnumValue("CNL001")] CancelledByUser,
    [EnumValue("CNL002")] CancelledBySiblingError,
    [EnumValue("CNL003")] CancelledByTimeout,
    // 时长参数防错门卫：AI 回传取消码主动作废本次调用（ADR 0216），非故障。
    [EnumValue("CNL004")] DurationConfirmCancelled,
}

/// <summary>
/// 工具错误码判定 — 把「哪些码算权限拒绝」「哪些码算预期结果」收敛到一处（TASK125 / TASK231）。
/// 消费方（CLI 的 <c>permission_denials</c> 收集、GUI 拒绝卡片、崩溃快照过滤器等）一律调这里，
/// 禁止各自散落 "PD002" 字面量或对结果文本做关键词匹配。
/// </summary>
public static class ToolErrorCodes {
    /// <summary>
    /// 是否属于权限拒绝。收录全部 <c>DeniedBy*</c>：
    /// 用户/策略/代理限制/远端策略/特性开关/hook 拒绝都算；
    /// <c>PR002 PermissionRequiredPendingConfirmation</c> 是「待确认」而非拒绝，不收录。
    /// </summary>
    public static bool IsPermissionDenial(string? errorCode) =>
        errorCode is not null && DenialCodes.Contains(errorCode);

    /// <summary>
    /// 是否属于「预期结果」而非缺陷 — 权限拒绝、等待用户确认、用户/兄弟任务取消。
    /// <para>
    /// 这些结果由策略或用户决定，工具已把可行动的说明交给 AI，不是程序故障；
    /// 崩溃快照（<c>/diag</c>）只收真正的缺陷，否则一次正常拒绝就会留下红点。
    /// </para>
    /// </summary>
    /// <param name="errorCode">工具结果的 <see cref="ToolResult.ErrorCode"/>。</param>
    /// <returns>预期结果返回 true。</returns>
    public static bool IsExpectedOutcome(string? errorCode) =>
        errorCode is not null && (DenialCodes.Contains(errorCode) || ExpectedOutcomeCodes.Contains(errorCode));

    /// <summary>
    /// 是否属于「瞬态可重试」— 只认 <c>EF005</c> / <c>EF006</c>（DSG064 D1）。
    /// <para>
    /// 消费方（托管重试策略等）一律走这里，**禁止对结果文本做关键词匹配**
    /// （沿用 TASK125 / TASK231 的纪律：结构化错误码是唯一判据）。
    /// </para>
    /// </summary>
    /// <param name="errorCode">工具结果的 <see cref="ToolResult.ErrorCode"/>。</param>
    /// <returns>瞬态可重试返回 true。</returns>
    public static bool IsTransient(string? errorCode) =>
        errorCode is not null && TransientCodes.Contains(errorCode);

    private static readonly FrozenSet<string> TransientCodes = new[] {
        ToolErrorCode.UpstreamTransient,
        ToolErrorCode.UpstreamRateLimited,
    }.Select(code => code.ToValue()).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> DenialCodes = new[] {
        ToolErrorCode.PermissionDeniedByUser,
        ToolErrorCode.PermissionDeniedByPolicy,
        ToolErrorCode.PermissionDeniedByAgentRestriction,
        ToolErrorCode.PermissionDeniedByRemotePolicy,
        ToolErrorCode.PermissionDeniedByFeatureFlag,
        ToolErrorCode.PermissionDeniedByHook,
    }.Select(code => code.ToValue()).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ExpectedOutcomeCodes = new[] {
        ToolErrorCode.PermissionRequiredNoHandler,
        ToolErrorCode.PermissionRequiredPendingConfirmation,
        ToolErrorCode.DurationConfirmRequired,
        ToolErrorCode.CancelledByUser,
        ToolErrorCode.CancelledBySiblingError,
        ToolErrorCode.CancelledByTimeout,
        ToolErrorCode.DurationConfirmCancelled,
    }.Select(code => code.ToValue()).ToFrozenSet(StringComparer.Ordinal);
}
