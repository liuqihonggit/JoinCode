namespace JoinCode.ChatCommands;

/// <summary>
/// /falv 命令子选项枚举 — 对应推理引擎的各类操作开关
/// </summary>
public enum FalvSubOption {
    /// <summary>
    /// 查看当前推理状态
    /// </summary>
    [EnumValue("--status")]
    Status,
    /// <summary>
    /// 触发三权裁决流程
    /// </summary>
    [EnumValue("--judge")]
    Judge,
    /// <summary>
    /// 查看证据链
    /// </summary>
    [EnumValue("--evidence")]
    Evidence,
    /// <summary>
    /// 查看预算状态
    /// </summary>
    [EnumValue("--budget")]
    Budget,
    /// <summary>
    /// 查看有限视锥状态
    /// </summary>
    [EnumValue("--cone")]
    Cone,
    /// <summary>
    /// 检测视锥冲突
    /// </summary>
    [EnumValue("--conflict")]
    Conflict,
    /// <summary>
    /// 重置推理引擎
    /// </summary>
    [EnumValue("--reset")]
    Reset,
}

/// <summary>
/// /falv 命令 — 结构化推理（三权分立 + 有限视锥 + 5维客观权重）
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Falv, Description = "结构化推理引擎（假定→验证→事实）", Usage = "/falv <假定内容> | /falv --status | /falv --judge | /falv --evidence | /falv --continue [rounds|tokens|both|default] | /falv --budget | /falv --cone | /falv --conflict | /falv --reset", Category = ChatCommandCategory.Law, ArgumentHint = "<假定内容|--status|--judge|--evidence|--continue|--budget|--cone|--conflict|--reset>")]
[ChatCommandArg("action", Type = "string", Description = "推理操作: 默认为假定内容(自由文本),或 --status/--judge/--evidence/--continue/--budget/--cone/--conflict/--reset 子命令", Enum = new[] { "--status", "--judge", "--evidence", "--continue", "--budget", "--cone", "--conflict", "--reset" })]
public sealed class FalvCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /falv 命令，根据参数分派到对应的推理操作（添加假定、查看状态、裁决、续费等）
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context);

        if (string.IsNullOrEmpty(args) || args is JccCliArgEnumConstants.HelpAlias__h or JccCliArgEnumConstants.Help) {
            ShowHelp();
            return ChatCommandResult.Continue();
        }

        var engine = ChatCommandBase.GetService<IReasoningEngine>(context, typeof(IReasoningEngine));
        if (engine is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}推理引擎未初始化{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        await DispatchAsync(engine, args, context).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static async Task DispatchAsync(IReasoningEngine engine, string args, ChatCommandContext context) {
        // 选项必须整词匹配：旧 StartsWith 会把 --continuex 当成 --continue + x，把 --continue bogus 静默按 default 续费
        if (ChatCommandBase.TryTakeSubCommand(args, JccCliArgEnumConstants.Continue, out var refillArg)) {
            if (refillArg.Length > 0 && refillArg.ToLowerInvariant() is not ("rounds" or "tokens" or "both" or "default")) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知续费方式: {refillArg}。用法: /falv --continue [rounds|tokens|both|default]{AnsiStyleEnumConstants.Reset}");
                return;
            }
            await ContinueReasoningAsync(engine, refillArg, context.CancellationToken).ConfigureAwait(false);
            return;
        }

        switch (FalvSubOptionExtensions.FromValue(args)) {
            case FalvSubOption.Status:
            ShowStatus(engine);
            break;
            case FalvSubOption.Judge:
            await engine.RunAdversarialProcessAsync(context.CancellationToken).ConfigureAwait(false);
            ShowVerdicts(engine);
            ShowBudgetIfExhausted(engine);
            break;
            case FalvSubOption.Evidence:
            ShowEvidence(engine);
            break;
            case FalvSubOption.Budget:
            ShowBudget(engine);
            break;
            case FalvSubOption.Cone:
            ShowCone(engine);
            break;
            case FalvSubOption.Conflict:
            ShowConflict(engine);
            break;
            case FalvSubOption.Reset:
            engine.Reset();
            TerminalHelper.WriteLine("推理引擎已重置 — DAG清空，预算恢复，视锥重置");
            break;
            default:
            // 拼错的 --xxx 不能当假定内容塞进推理引擎（--judgex 曾会静默加入一条假假定）
            if (args.StartsWith("--", StringComparison.Ordinal)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {args}{AnsiStyleEnumConstants.Reset}");
                ShowHelp();
                break;
            }
            await AddAssumptionAsync(engine, args, context.CancellationToken).ConfigureAwait(false);
            ShowBudgetIfExhausted(engine);
            break;
        }
    }

    private static async Task AddAssumptionAsync(IReasoningEngine engine, string content, CancellationToken ct) {
        var assumption = new DataItem {
            Content = content,
            State = DataState.Assumption,
            Source = "用户输入",
        };

        await engine.AddAssumptionsAsync([assumption], ct).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Primary}[假定]{AnsiStyleEnumConstants.Reset} {content}");
    }

    private static async Task ContinueReasoningAsync(IReasoningEngine engine, string refillArg, CancellationToken ct) {
        var mode = ParseRefillMode(refillArg);
        var budget = engine.GetBudgetStatus();

        if (!budget.IsAnyExhausted) {
            TerminalHelper.WriteLine($"预算尚未耗尽 — 轮次:{budget.RoundsUsed}/{budget.RoundsBudget} token:{budget.TokensUsed}/{budget.TokensBudget}");
            TerminalHelper.WriteLine("仍可继续推理，输入 /falv --judge 即可");
            return;
        }

        var causeLabel = budget.ExhaustionCause switch {
            BudgetExhaustionCause.Rounds => "轮次预算耗尽",
            BudgetExhaustionCause.Tokens => "Token预算耗尽",
            BudgetExhaustionCause.Both => "轮次和Token预算均耗尽",
            _ => "未知原因",
        };

        TerminalHelper.WriteLine($"{TerminalColors.Warning}[预算耗尽]{AnsiStyleEnumConstants.Reset} {causeLabel}");
        TerminalHelper.WriteLine($"续费方式: {mode.ToValue()}");
        TerminalHelper.WriteLine("继续推理中...");

        await engine.ContinueAsync(mode, ct: ct).ConfigureAwait(false);
        ShowVerdicts(engine);
        ShowBudgetIfExhausted(engine);
    }

    private static BudgetRefillMode ParseRefillMode(string arg) {
        return arg.ToLowerInvariant() switch {
            "rounds" => BudgetRefillMode.RoundsOnly,
            "tokens" => BudgetRefillMode.TokensOnly,
            "both" => BudgetRefillMode.Both,
            "default" or "" => BudgetRefillMode.Default,
            _ => BudgetRefillMode.Default,
        };
    }

    private static void ShowBudgetIfExhausted(IReasoningEngine engine) {
        var budget = engine.GetBudgetStatus();
        if (!budget.IsAnyExhausted) return;

        var causeLabel = budget.ExhaustionCause switch {
            BudgetExhaustionCause.Rounds => $"{TerminalColors.Warning}轮次预算耗尽{AnsiStyleEnumConstants.Reset}",
            BudgetExhaustionCause.Tokens => $"{TerminalColors.Warning}Token预算耗尽{AnsiStyleEnumConstants.Reset}",
            BudgetExhaustionCause.Both => $"{TerminalColors.Error}轮次和Token预算均耗尽{AnsiStyleEnumConstants.Reset}",
            _ => string.Empty,
        };

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"⚠ {causeLabel}");
        TerminalHelper.WriteLine($"  轮次: {budget.RoundsUsed}/{budget.RoundsBudget}  Token: {budget.TokensUsed}/{budget.TokensBudget}");
        TerminalHelper.WriteLine("  使用 /falv --continue [rounds|tokens|both|default] 续费并继续推理");
    }

    private static void ShowStatus(IReasoningEngine engine) {
        var summary = engine.GetSummary();
        TerminalHelper.WriteLine("=== 推理引擎状态 ===");
        TerminalHelper.WriteLine($"  假定: {summary.TotalAssumptions}");
        TerminalHelper.WriteLine($"  已验证: {summary.TotalVerified}");
        TerminalHelper.WriteLine($"  事实: {summary.TotalFacts}");
        TerminalHelper.WriteLine($"  被驳斥: {summary.TotalRejected}");
        TerminalHelper.WriteLine($"  待补充: {summary.TotalPendingEvidence}");
        TerminalHelper.WriteLine($"  证据总数: {summary.TotalEvidence}");

        if (summary.LastRunAt.HasValue) {
            TerminalHelper.WriteLine($"  最近裁决: {summary.LastRunAt.Value:HH:mm:ss}");
        }

        TerminalHelper.WriteLine();
        ShowBudget(engine);

        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine("=== 所有数据项 ===");
        var items = engine.GetAllItems().ToList();
        if (items.Count == 0) {
            TerminalHelper.WriteLine("  (暂无数据)");
        }
        foreach (var item in items) {
            var stateLabel = item.State switch {
                DataState.Fact => $"{TerminalColors.Primary}事实{AnsiStyleEnumConstants.Reset}",
                DataState.Verified => "已验证",
                DataState.Rejected => $"{TerminalColors.Error}被驳斥{AnsiStyleEnumConstants.Reset}",
                DataState.PendingEvidence => $"{TerminalColors.Warning}待补充{AnsiStyleEnumConstants.Reset}",
                _ => "假定",
            };
            TerminalHelper.WriteLine($"  [{stateLabel}] {item.Content} (置信度:{item.Confidence}%)");
        }
    }

    private static void ShowBudget(IReasoningEngine engine) {
        var budget = engine.GetBudgetStatus();
        TerminalHelper.WriteLine("=== 预算状态 ===");

        var roundsColor = budget.IsRoundsExhausted ? TerminalColors.Error : TerminalColors.Primary;
        var tokensColor = budget.IsTokensExhausted ? TerminalColors.Error : TerminalColors.Primary;

        TerminalHelper.WriteLine($"  轮次: {roundsColor}{budget.RoundsUsed}/{budget.RoundsBudget}{AnsiStyleEnumConstants.Reset} (剩余 {budget.RoundsRemaining})");
        TerminalHelper.WriteLine($"  Token: {tokensColor}{budget.TokensUsed}/{budget.TokensBudget}{AnsiStyleEnumConstants.Reset} (剩余 {budget.TokensRemaining})");

        if (budget.IsAnyExhausted) {
            var cause = budget.ExhaustionCause switch {
                BudgetExhaustionCause.Rounds => "轮次先触底",
                BudgetExhaustionCause.Tokens => "Token先触底",
                BudgetExhaustionCause.Both => "同时触底",
                _ => string.Empty,
            };
            TerminalHelper.WriteLine($"  {TerminalColors.Warning}⚠ {cause} — 使用 /falv --continue 续费{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static void ShowCone(IReasoningEngine engine) {
        TerminalHelper.WriteLine("=== 有限视锥 ===");

        foreach (var role in Enum.GetValues<JoinCode.Abstractions.Models.Agent.AgentRole>()) {
            var expanded = engine.ExpandFragment(role, FragmentId.From(string.Empty), "*");
            var coneContext = engine switch {
                ReasoningEngine re => re.ConeOrchestrator.GetRole(role)?.GetConeContext() ?? "无数据",
                _ => "不可用"
            };

            TerminalHelper.WriteLine($"  [{role}] 活跃片段:");
            if (coneContext == "无数据" || string.IsNullOrEmpty(coneContext)) {
                TerminalHelper.WriteLine("    暂无数据");
            } else {
                foreach (var line in coneContext.Split('\n').Take(10)) {
                    TerminalHelper.WriteLine($"    {line}");
                }
            }

            TerminalHelper.WriteLine();
        }
    }

    private static void ShowConflict(IReasoningEngine engine) {
        TerminalHelper.WriteLine("=== 视锥冲突检测 ===");

        var result = engine.DetectConeConflict(JoinCode.Abstractions.Models.Agent.AgentRole.Prosecutor, JoinCode.Abstractions.Models.Agent.AgentRole.Defender);
        TerminalHelper.WriteLine($"  控方结论: {string.Join(" -> ", result.RoleAConclusions)}");
        TerminalHelper.WriteLine($"  辩方结论: {string.Join(" -> ", result.RoleBConclusions)}");
        TerminalHelper.WriteLine($"  冲突状态: {(result.HasConflict ? $"{TerminalColors.Warning}存在冲突{AnsiStyleEnumConstants.Reset}" : "无冲突")}");

        TerminalHelper.WriteLine();
        var judgeResult = engine.DetectConeConflict(JoinCode.Abstractions.Models.Agent.AgentRole.Prosecutor, JoinCode.Abstractions.Models.Agent.AgentRole.Judge);
        TerminalHelper.WriteLine($"  控方-法官冲突: {(judgeResult.HasConflict ? $"{TerminalColors.Warning}存在{AnsiStyleEnumConstants.Reset}" : "无")}");

        var defJudgeResult = engine.DetectConeConflict(JoinCode.Abstractions.Models.Agent.AgentRole.Defender, JoinCode.Abstractions.Models.Agent.AgentRole.Judge);
        TerminalHelper.WriteLine($"  辩方-法官冲突: {(defJudgeResult.HasConflict ? $"{TerminalColors.Warning}存在{AnsiStyleEnumConstants.Reset}" : "无")}");
    }

    private static void ShowVerdicts(IReasoningEngine engine) {
        TerminalHelper.WriteLine("=== 裁决结果 ===");
        var facts = engine.GetFacts().ToList();
        foreach (var fact in facts) {
            TerminalHelper.WriteLine($"  {TerminalColors.Primary}事实{AnsiStyleEnumConstants.Reset}: {fact.Content} (置信度:{fact.Confidence}%)");
        }

        var rejected = engine.GetAllItems().Where(x => x.State == DataState.Rejected).ToList();
        foreach (var item in rejected) {
            TerminalHelper.WriteLine($"  {TerminalColors.Error}被驳斥{AnsiStyleEnumConstants.Reset}: {item.Content}");
        }

        var pending = engine.GetAllItems().Where(x => x.State == DataState.PendingEvidence).ToList();
        foreach (var item in pending) {
            TerminalHelper.WriteLine($"  {TerminalColors.Warning}待补充{AnsiStyleEnumConstants.Reset}: {item.Content}");
        }

        var verified = engine.GetAllItems().Where(x => x.State == DataState.Verified).ToList();
        foreach (var item in verified) {
            TerminalHelper.WriteLine($"  已验证(部分接受): {item.Content} (置信度:{item.Confidence}%)");
        }

        if (facts.Count + rejected.Count + pending.Count + verified.Count == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}  (暂无裁决数据，可先通过 /falv <假定内容> 添加后运行 /falv --judge){AnsiStyleEnumConstants.Reset}");
        }
    }

    private static void ShowEvidence(IReasoningEngine engine) {
        TerminalHelper.WriteLine("=== 证据链 ===");
        foreach (var ev in engine.GetAllEvidence()) {
            var verifiedLabel = ev.IsUrlVerified ? "✓" : "?";
            TerminalHelper.WriteLine($"  [{ev.Category}] {ev.Content} (信任度:{ev.TrustLevel}, 提交方:{ev.SubmittedBy}, URL验证:{verifiedLabel})");
        }

        if (!engine.GetAllEvidence().Any()) {
            TerminalHelper.WriteLine("  暂无证据");
        }
    }

    private static void ShowHelp() {
        TerminalHelper.WriteLine("用法: /falv <假定内容> | /falv --status | /falv --judge | /falv --evidence | /falv --continue [rounds|tokens|both|default] | /falv --budget | /falv --cone | /falv --conflict | /falv --reset");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("结构化推理引擎 — 假定→验证→事实 三态跃迁");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("  <内容>                          添加一个假定");
        TerminalHelper.WriteLine("  --status                        查看当前推理状态（含预算）");
        TerminalHelper.WriteLine("  --judge                         触发三权裁决（控方→辩方→法官）");
        TerminalHelper.WriteLine("  --evidence                      查看证据链");
        TerminalHelper.WriteLine("  --continue [rounds|tokens|both|default]  续费并继续推理");
        TerminalHelper.WriteLine("  --budget                        查看预算状态");
        TerminalHelper.WriteLine("  --cone                          查看有限视锥状态");
        TerminalHelper.WriteLine("  --conflict                      检测视锥冲突");
        TerminalHelper.WriteLine("  --reset                         重置推理引擎");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("续费方式:");
        TerminalHelper.WriteLine("  rounds   仅续费轮次预算");
        TerminalHelper.WriteLine("  tokens   仅续费Token预算");
        TerminalHelper.WriteLine("  both     同时续费轮次和Token");
        TerminalHelper.WriteLine("  default  按配置默认方式续费（仅续费已耗尽项）");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("证明标准预设（代码配置 ReasoningPreset 枚举）:");
        TerminalHelper.WriteLine("  Murder   杀人罪 — 证据阈值最高，闭环锁死，排除合理怀疑");
        TerminalHelper.WriteLine("  Panda    吃熊猫罪 — 证据阈值动态，视情节浮动（默认）");
        TerminalHelper.WriteLine("  Divorce  离婚官司 — 证据阈值最低，高度盖然性即可");
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("核心机制:");
        TerminalHelper.WriteLine("  有限视锥  每个角色有独立的观察窗口，自动折叠/展开");
        TerminalHelper.WriteLine("  5维权重   来源(30%)+类型(25%)+验证(20%)+佐证(15%)+时效(10%)");
        TerminalHelper.WriteLine("  链式传播  PageRank风格衰减，双向传播证据链权重");
        TerminalHelper.WriteLine("  贝叶斯    高斯共轭后验更新，信念可收敛");
    }
}