namespace JoinCode.Cli.Output;

/// <summary>
/// <c>interrupt</c> 子类型（TASK148 骨架的参照实现，语义沿用 TASK142-B）：
/// 应答空载荷 + 请求取消在途回合。取消动作本身不在这里执行 —— handler 不持有回合句柄，
/// 由调用方读 <see cref="SdkControlOutcome.CancelActiveTurn"/> 后调用自己的取消器（现网是
/// <c>NonInteractiveModeRunner.TurnCancellation.CancelActive</c>）。
/// </summary>
public sealed class InterruptControlHandler : ISdkControlHandler {
    /// <summary>协议子类型名。</summary>
    public string Subtype => "interrupt";

    /// <summary>确认收到并请求取消在途回合。</summary>
    /// <param name="command">控制请求</param>
    /// <returns>处理结果</returns>
    public SdkControlOutcome Handle(SdkControlCommand command) =>
        SdkControlOutcome.Interrupt(command.RequestId);
}

/// <summary>
/// <c>set_permission_mode</c> 子类型（TASK148 骨架的参照实现，语义沿用 TASK143）：
/// 解析 → 应用 → 回**实际生效值**；未知值 / 引擎无权限系统 / 缺 mode 都回 error。
/// <para>解析与应用交给 <see cref="PermissionModeApplierFactory"/>（唯一数据源：合法值清单、
/// 失败文案、bypass 安全闸说明都在那里），本 handler 只负责协议字段与应答形状。</para>
/// </summary>
public sealed class SetPermissionModeControlHandler : ISdkControlHandler {
    private readonly Func<string, string?>? _applyPermissionMode;

    /// <summary>
    /// 构造 handler。
    /// </summary>
    /// <param name="applyPermissionMode">
    /// 应用器：协议字符串 → 实际生效模式字符串；返回 <c>null</c> = 未知值或引擎无权限系统。
    /// </param>
    public SetPermissionModeControlHandler(Func<string, string?>? applyPermissionMode) =>
        _applyPermissionMode = applyPermissionMode;

    /// <summary>协议子类型名。</summary>
    public string Subtype => "set_permission_mode";

    /// <summary>应用权限模式并按实际生效值应答。</summary>
    /// <param name="command">控制请求（<c>request.mode</c> 为所需字段）</param>
    /// <returns>处理结果</returns>
    public SdkControlOutcome Handle(SdkControlCommand command) {
        var mode = SdkControlPayload.ReadString(command.Payload, "mode");
        if (string.IsNullOrWhiteSpace(mode))
            return SdkControlOutcome.Reject(
                command.RequestId,
                $"set_permission_mode 缺 request.mode；合法值：{PermissionModeApplierFactory.ValidPermissionModes}。");

        // 确定性失败不回 success：否则客户端以为权限已放宽，后续工具调用被拒时无法归因。
        return _applyPermissionMode?.Invoke(mode) is { } effectiveMode
            ? SdkControlOutcome.Acknowledge(command.RequestId, effectiveMode)
            : SdkControlOutcome.Reject(command.RequestId, PermissionModeApplierFactory.DescribeFailure(mode));
    }
}

/// <summary>
/// <c>set_model</c> 子类型（TASK150）：解析（别名 / <c>default</c>）→ 校验已注册 → 写回运行期配置 →
/// 回**实际生效模型**。<c>model</c> 缺省等价于 <c>default</c>（对齐基准
/// <c>print.ts</c>：<c>message.request.model ?? 'default'</c>）。
/// <para>接入成本只有本类 + 一次注册 —— payload 里的 <c>model</c> 由 handler 自读，
/// 不回到共享 DTO 加字段（TASK148 骨架的设计兑现）。</para>
/// </summary>
public sealed class SetModelControlHandler : ISdkControlHandler {
    private readonly Func<string, SdkModelSwitchResult>? _applyModel;

    /// <summary>
    /// 构造 handler。
    /// </summary>
    /// <param name="applyModel">
    /// 应用器：协议字符串 → 实际生效模型或失败原因；<c>null</c> = 引擎没有模型切换能力。
    /// </param>
    public SetModelControlHandler(Func<string, SdkModelSwitchResult>? applyModel) => _applyModel = applyModel;

    /// <summary>协议子类型名。</summary>
    public string Subtype => "set_model";

    /// <summary>应用模型切换并按实际生效值应答。</summary>
    /// <param name="command">控制请求（<c>request.model</c> 可缺省）</param>
    /// <returns>处理结果</returns>
    public SdkControlOutcome Handle(SdkControlCommand command) {
        // 缺 model 不是错误：基准侧把「没给」当成「回落到默认模型」，
        // 客户端表达「恢复默认」不必知道当前供应商的默认模型叫什么。
        var requested = SdkControlPayload.ReadString(command.Payload, "model");
        if (string.IsNullOrWhiteSpace(requested))
            requested = SdkModelSwitchApplier.DefaultModelSentinel;

        if (_applyModel is null)
            return SdkControlOutcome.Reject(
                command.RequestId,
                "set_model 无法应用：引擎未提供模型切换能力（IFastModeService 未注册）。");

        var result = _applyModel(requested);
        if (result.Error is { } error)
            return SdkControlOutcome.Reject(command.RequestId, error);

        var outcome = SdkControlOutcome.Acknowledge(
            command.RequestId, "model", result.ModelId ?? requested);
        // 成功但结果与请求值不同（快速模式占着请求模型）时，别把它伪装成失败，也别瞒着。
        return result.Warning is { } warning ? outcome with { Diagnostic = warning } : outcome;
    }
}
