namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// 技能 / 命令正文的 PreSkillShellCommand hook 公共派发入口 — 技能工具入口与自定义斜杠命令展开链路共用同一套判定口径：
/// 总开关关闭、容器无管理器、hook 放行或派发失败时原样返回；命中拒绝时返回 hook 剥离后的正文。
/// </summary>
public static class PreSkillShellCommandHookDispatcher {
    /// <summary>
    /// 派发 PreSkillShellCommand hook 处理一段正文；未命中或派发失败（取消除外）时返回原正文。
    /// </summary>
    /// <param name="services">DI 容器（可选；解析 <see cref="IPreSkillShellCommandHookManager"/>）。</param>
    /// <param name="skillName">技能 / 命令名（随 hook 载荷上报）。</param>
    /// <param name="content">待检查的正文。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>处理后的正文；未命中时等于原正文。</returns>
    public static async Task<string> ApplyAsync(IServiceProvider? services, string skillName, string content, CancellationToken ct) {
        if (!JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.PreSkillInlineHookEnabled) return content;
        if (string.IsNullOrEmpty(content)) return content;
        if (services?.GetService(typeof(IPreSkillShellCommandHookManager)) is not IPreSkillShellCommandHookManager manager) return content;
        try {
            var decision = await manager.CheckAsync(skillName, content, ct).ConfigureAwait(false);
            return ResolveContent(content, decision);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception) {
            return content;
        }
    }

    /// <summary>
    /// 根据 hook 判定结果得到最终正文：未拒绝返回原正文；被拒返回 hook 处理后的正文。
    /// </summary>
    /// <param name="original">原正文。</param>
    /// <param name="decision">hook 判定结果。</param>
    /// <returns>最终正文。</returns>
    public static string ResolveContent(string original, SkillShellDecision decision)
        => !string.IsNullOrEmpty(decision.Message) ? decision.Content : original;
}
