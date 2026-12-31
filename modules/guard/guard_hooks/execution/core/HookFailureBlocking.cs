namespace Core.Hooks;

/// <summary>
/// 钩子失败升格 — 对齐 Codex 0.173 / Claude Code 2.1.317 的 <c>onFailure: block</c>：
/// 声明了该选项的钩子执行失败（非零退出 / 异常 / 超时）时，把非阻塞错误升格为阻塞结果，由调用方拒绝本次工具执行。
/// </summary>
public static class HookFailureBlocking {
    /// <summary><c>onFailure</c> 取该值（忽略大小写与首尾空白）表示失败即阻断。</summary>
    public const string BlockValue = "block";

    /// <summary>钩子是否声明了 <c>onFailure: block</c> 且总开关已打开。</summary>
    /// <param name="hook">待判定的钩子配置。</param>
    /// <returns>已武装返回 <see langword="true"/>。</returns>
    public static bool IsArmed(HookCommand hook) {
        return JccFeatureFlags.HookFailureBlockEnabled
            && string.Equals(hook.OnFailure?.Trim(), BlockValue, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>把失败结果按 <c>onFailure: block</c> 升格为阻塞；非失败结果、未声明该选项或总开关关闭时原样返回。</summary>
    /// <param name="hook">产生结果的钩子配置。</param>
    /// <param name="result">钩子执行结果。</param>
    /// <returns>升格后的结果，或原结果。</returns>
    public static HookResult Promote(HookCommand hook, HookResult result) {
        if (result.Outcome != HookOutcome.NonBlockingError || !IsArmed(hook)) {
            return result;
        }

        var shown = hook.GetDisplayText();
        var reason = string.IsNullOrWhiteSpace(result.Message) ? "未提供失败详情" : result.Message.Trim();
        var message = JccFeatureFlags.HookFailureBlockDetailEnabled
            ? $"钩子 {shown} 执行失败，按 onFailure=block 阻断本次执行：{reason}"
            : "钩子执行失败（onFailure=block），已阻断本次执行";
        return HookResult.Blocking(error: message, command: shown, message: message);
    }
}
