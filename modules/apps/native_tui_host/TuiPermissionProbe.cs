namespace NativeTui.Host;

/// <summary>
/// 权限确认对话框真机诊断探针（TASK220）— 开启 <c>JCC_TUI_PERMISSION_PROBE=1</c> 后，
/// 在真实宿主、真实 <see cref="TuiPermissionBridge"/>、真实渲染/按键链路上连续触发三次确认：
/// Allow / AlwaysAllow / Deny（含 ruleContent 原因区），结果经 <see cref="BridgeEvent.SystemNotice"/> 回显。
/// <para>
/// 不调 LLM、不消耗额度：只替换「谁发起 Confirm」这一环（原为引擎工具执行网关），
/// 对话框渲染、模态按键、TCS 解除、主循环恢复全部走生产代码。仅用于逐帧真机验收，
/// 默认关闭，对正常路径零影响。
/// </para>
/// </summary>
internal static class TuiPermissionProbe {
    private static readonly int WarmupMs = FeatureFlagCatalog.GetInt("TuiPermissionProbe.WarmupMs"); // yaml默认 2500
    private static readonly int BetweenCasesMs = FeatureFlagCatalog.GetInt("TuiPermissionProbe.BetweenCasesMs"); // yaml默认 350

    private static readonly (string Tool, string Prompt, string? Rule)[] Cases = [
        // TASK221 — 用 PathPermissionChecker 的真实 ask 句式复现路径重复（不是自造文案）。
        ("Read", "读取路径 C:\\jcc-probe\\sample.txt 需要用户确认。", null),
        ("Bash", "执行 git status --short？", null),
        ("Write", "写入示例文件 C:\\jcc-probe\\out.txt？", "path:C:\\jcc-probe\\out.txt"),
    ];

    /// <summary>是否启用探针 — 未设置 / 0 / false / no 均视为关闭。</summary>
    internal static bool Enabled {
        get {
            var raw = Environment.GetEnvironmentVariable(JccEnvVar.TuiPermissionProbe.ToValue());
            return raw is { Length: > 0 }
                && !raw.Equals("0", StringComparison.OrdinalIgnoreCase)
                && !raw.Equals("false", StringComparison.OrdinalIgnoreCase)
                && !raw.Equals("no", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 从后台线程启动探针（fire-and-forget）— 必须在 <see cref="TuiPermissionBridge.Bind"/> 之后调用。
    /// </summary>
    internal static void Start(EngineSession session) {
        if (!Enabled) return;

        _ = Task.Run(async () => {
            try {
                await Task.Delay(WarmupMs).ConfigureAwait(false);
                foreach (var (tool, prompt, rule) in Cases) {
                    var result = session.PermissionBridge.Confirm(tool, prompt, rule);
                    session.Client.Enqueue(new BridgeEvent.SystemNotice(
                        $"[probe] {tool} → {result.Action}" +
                        (result.Feedback is null ? string.Empty : $"（反馈：{result.Feedback}）")));
                    await Task.Delay(BetweenCasesMs).ConfigureAwait(false);
                }
                session.Client.Enqueue(new BridgeEvent.SystemNotice("[probe] 三次权限确认完成 — 主循环仍可继续输入"));
            } catch (Exception ex) {
                session.Client.Enqueue(new BridgeEvent.SystemNotice($"[probe] 异常：{ex.Message}"));
            }
        });
    }
}
