namespace Core.Hooks.Lifecycle;

/// <summary>PreSkillShellCommand Hook 管理器 — 技能 / 命令加载时把内联 Shell 命令交给 hook 判定，被拒时按开关剥离</summary>
public sealed partial class PreSkillShellCommandHookManager : ServiceEntity, IPreSkillShellCommandHookManager {
    private readonly IHookOrchestrator _orchestrator;
    private readonly ILogger<PreSkillShellCommandHookManager>? _logger;

    /// <summary>构造函数 — 注入 Hook 编排器与可选日志器</summary>
    /// <param name="orchestrator">Hook 编排器。</param>
    /// <param name="logger">日志记录器（可选）。</param>
    public PreSkillShellCommandHookManager(IHookOrchestrator orchestrator, ILogger<PreSkillShellCommandHookManager>? logger = null) {
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<SkillShellDecision> CheckAsync(string skillName, string content, CancellationToken ct = default) {
        if (!JccFeatureFlags.PreSkillInlineHookEnabled || string.IsNullOrEmpty(content))
            return new SkillShellDecision(content, [], null);
        var commands = SkillInlineShellCommands.Extract(content);
        if (commands.Count == 0)
            return new SkillShellDecision(content, [], null);

        var payload = new Dictionary<string, JsonElement> {
            ["skill_name"] = JsonElementHelper.FromString(skillName),
            ["commands"] = JsonSerializer.SerializeToElement(commands, Core.Hooks.Configuration.HooksJsonContext.Default.ListString)
        };
        string? message = null;
        await foreach (var result in _orchestrator.ExecuteHooksAsync(
            HookEvent.PreSkillShellCommand,
            payload,
            sessionId: null,
            cancellationToken: ct).ConfigureAwait(false)) {
            if (result.Outcome == HookOutcome.Blocking || result.PreventContinuation) {
                message = string.IsNullOrWhiteSpace(result.Message) ? "内联 Shell 命令被 PreSkillShellCommand hook 拒绝" : result.Message;
                break;
            }
        }
        if (message is null)
            return new SkillShellDecision(content, [], null);
        _logger?.LogInformation("PreSkillShellCommand hook refused {Count} inline shell command(s) for skill {SkillName}: {Message}",
            commands.Count, skillName, message);
        if (!JccFeatureFlags.PreSkillInlineHookStripEnabled)
            return new SkillShellDecision(content, [], message);
        return new SkillShellDecision(SkillInlineShellCommands.RemoveRefused(content, commands), commands, message);
    }
}
