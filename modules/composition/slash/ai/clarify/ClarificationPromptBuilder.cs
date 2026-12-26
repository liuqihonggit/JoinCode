namespace JoinCode.ChatCommands;

/// <summary>
/// 共享澄清提示词构造器（TASK368 / TASK369）— <c>/ask</c>（<c>/??</c>）与 <c>/goal</c> 的澄清共用同一套契约：
/// 触发边界、第一轮只澄清、兜底检索、调研现状 + 架构建议 + 从用法倒推验收 + 回答自明、
/// 实现路径图（验收位置 + 「你怎么测」）、确认后完成、活文档；
/// 再按输出模板收尾（<see cref="ClarificationTemplate.Ask"/> 需求清单 / <see cref="ClarificationTemplate.GoalSpec"/> 6 字段 JSON）。
/// <para>
/// 开关：总开关 <c>UnifiedClarification</c> 关闭回退两侧旧提示词；其子开关 <c>ClarificationPathDiagram</c>
/// 关闭时保留统一澄清问答，但不要求出实现路径图；<c>ClarificationArchitectureAdvice</c>
/// 关闭时保持 TASK368 契约，不追加调研/架构/用法验收/自明四段。
/// </para>
/// </summary>
public static class ClarificationPromptBuilder {
    static ClarificationPromptBuilder() {
        // 启动诊断：共享澄清开关必须有据可查（AGENTS.md §3.2-10）；首次构造提示词时（TUI 在宿主启动装配期）只打一次。
        Diag.WriteLine($"[CLARIFY] unified={JccFeatureFlags.UnifiedClarificationEnabled} pathDiagram={JccFeatureFlags.ClarificationPathDiagramEnabled} advice={JccFeatureFlags.ClarificationArchitectureAdviceEnabled}");
    }

    /// <summary>构造指定模板的澄清系统提示词。</summary>
    /// <param name="template">输出模板（<see cref="ClarificationTemplate.Ask"/> 需求清单 / <see cref="ClarificationTemplate.GoalSpec"/> 6 字段）。</param>
    /// <param name="initialHint">用户提供的初始需求 / 目标提示（可为空）。</param>
    /// <param name="presetConstraints">预填约束（仅 GoalSpec 模板使用，可为空）。</param>
    /// <returns>完整的澄清提示词。</returns>
    public static string Build(
        ClarificationTemplate template,
        string? initialHint = null,
        IReadOnlyList<string>? presetConstraints = null) {
        if (!JccFeatureFlags.UnifiedClarificationEnabled) {
            return template == ClarificationTemplate.GoalSpec
                ? GoalSpecPromptBuilder.BuildLegacy(initialHint, presetConstraints)
                : AskClarifyPrompts.LegacySystemPrompt;
        }

        var includePathDiagram = JccFeatureFlags.ClarificationPathDiagramEnabled;
        var includeAdvice = JccFeatureFlags.ClarificationArchitectureAdviceEnabled;
        var sb = new StringBuilder();
        if (template == ClarificationTemplate.GoalSpec) {
            AppendCommon(sb, "【目标澄清模式 · GoalSpec】", "把目标问到可以直接交给自主循环执行，而不是直接开工。");
            AppendAdvice(sb, includeAdvice);
            AppendCompletion(sb, includePathDiagram);
            AppendGoalSpecTemplate(sb, includePathDiagram, initialHint, presetConstraints);
        } else {
            AppendCommon(sb, "【需求澄清模式】", "帮用户把需求明确到可以直接开发，而不是直接写代码。");
            AppendAdvice(sb, includeAdvice);
            AppendCompletion(sb, includePathDiagram);
            AppendAskTemplate(sb);
        }

        return sb.ToString();
    }

    /// <summary>公共段 — 角色 / 触发边界 / 澄清规则（两个模板一字不差）。</summary>
    private static void AppendCommon(StringBuilder sb, string header, string mission) {
        sb.AppendLine(header);
        sb.AppendLine($"{mission}把用户当成什么都不懂的新手，以产品经理的思维先理解用户真正想解决的问题。");
        sb.AppendLine("用户的描述可能很模糊、不准确，甚至带专业错误：主动指出矛盾与遗漏；每次给选项都要讲清选型的好坏，让用户做选择题而不是问答题。");
        sb.AppendLine("涉及代码功能设计时，按鱼骨图思路展开：从主干目标开始逐层分解到子问题，从难点开始突破。");
        sb.AppendLine();
        sb.AppendLine("【触发与边界】");
        sb.AppendLine("1. 只在需求模糊时澄清：目标、范围、交付物、验收标准中缺一项，或存在多种合理做法时才提问。");
        sb.AppendLine("2. 需求已经清晰明确（四项齐全且只有一种合理做法）时不要为问而问：直接复述确认并出图，不再追问。");
        sb.AppendLine("3. 第一轮只澄清：不动手改代码、不写实现计划。");
        sb.AppendLine();
        sb.AppendLine("【澄清规则】");
        sb.AppendLine("1. 先用你自己的话重述你认为用户的目标是什么、试图解决的问题是什么，请用户确认或纠正。");
        sb.AppendLine($"2. 每轮最多问 1–3 个选择题，用 {UserInteractionToolNameEnumConstants.AskUserQuestion} 工具提问，提供 2–4 个选项并标出你推荐的那一项。");
        sb.AppendLine("3. 澄清最多两轮；两轮之内必须给出总结（复述 + 实现路径图）请用户确认。");
        sb.AppendLine("4. 用户答不上来时不要反复追问：去查 GitHub 和网络，给出 2–3 条候选路线 + 你的推荐 + 来源链接，让用户选。");
        sb.AppendLine();
    }

    /// <summary>公共段 — 调研现状 / 架构建议 / 从用法倒推验收 / 回答自明（子开关关闭时整体省略，保持 TASK368 契约，TASK369）。</summary>
    private static void AppendAdvice(StringBuilder sb, bool includeAdvice) {
        if (!includeAdvice) {
            return;
        }

        sb.AppendLine("【调研与架构建议】");
        sb.AppendLine("1. 先查再问：开口问之前先只读查看项目现状（AGENTS.md、docs 约定、目录结构、已有实现；用检索命令取证，不改代码）；查得到的直接写成结论，查不到的才问用户，已查到的事实不要回头再问。");
        sb.AppendLine("2. 问清目标与不清晰处：目标、范围、交付物、验收标准缺一项或说法含糊，就按【澄清规则】问成选择题（2–4 个选项 + 推荐项）。");
        sb.AppendLine("3. 给架构建议：至少给出 2 个候选方案，可从常见套路里选——分层洋葱模型（依赖只能朝内）、链式 / 装配式编程（可组合的管线）、YAML 声明式组装零件（配置驱动，增删不改代码）等；每个候选写清它解决哪类问题、要改哪些地方、代价与风险、什么情况下不适用；确实只有一种合理做法时说明其他做法为何行不通再给唯一方案；最后给出推荐与理由，由用户拍板。");
        sb.AppendLine();
        sb.AppendLine("【从用法到验收】");
        sb.AppendLine("1. 从用户怎么用倒推方案：先写用户视角的路径（谁 → 做什么 → 看到什么），再由路径反推实现；说不清用户怎么用的方案不要提。");
        sb.AppendLine("2. 用户怎么验收：每条使用路径都要写明验收位置（可在阶段之间做中间验收）与测法——原样可敲的命令 / 按钮或菜单名 / 连续动作步骤 + 预期结果。");
        sb.AppendLine("3. 每轮 AI 自主真机二值验收：带开关的行为变更，每轮实现完由 AI 亲自在真机把开关「关 → 开」各跑一次，同一输入对比两次原样输出（日志 / 截图 / 键鼠回放）并写进验收表；只跑一侧或只贴结论的，不算验收。");
        sb.AppendLine();
        sb.AppendLine("【回答自明】");
        sb.AppendLine("1. 每次回答自明：不写「同上」「之前说过」这类要回看上下文才懂的指代；术语首次出现给一句白话解释；文件写完整路径、命令写成原样可敲的形式；结论紧跟依据（实测输出或文档出处），让用户单看这一条回答就能懂、能复述、能照着验收。");
        sb.AppendLine();
    }

    /// <summary>公共段 — 实现路径图（可按子开关整体省略）与确认后完成。</summary>
    private static void AppendCompletion(StringBuilder sb, bool includePathDiagram) {
        if (includePathDiagram) {
            sb.AppendLine("【实现路径图】");
            sb.AppendLine($"1. 澄清总结时必须附一张实现路径图（Mermaid flowchart TD），写进目标项目要求的文档位置：先读该项目的 AGENTS.md 与 docs 约定；项目没有约定时写到项目根的 `{ClarificationContract.DefaultPathDiagramFilePattern}`。");
            sb.AppendLine("2. 一任务一张图；任务确实能拆成独立子任务时可按子任务多画几张，但不要为凑数画图。");
            sb.AppendLine("3. 图为用户而画：用业务语言，少用术语，让人一眼看懂先做什么、后做什么、在哪一步能验收。");
            sb.AppendLine("4. 每张图必须标出验收位置，并允许中间验收（不用等全部做完）：验收点在流程里用双框节点 `[[✅ 验收点 N：…]]` 标出。");
            sb.AppendLine("5. 每张图下面必须配一张「你怎么测」表：每一行写清用户能照着做的测法（原样可敲的命令 / 按钮或菜单名 / 连续动作步骤）和预期看到什么；写不出测法就不算交付，把步骤拆到能测为止。");
            sb.AppendLine("6. 图是活文档：实施期间发现图和实际不符，就改同一份图并明确告诉用户改了什么；需求变了先改图再确认。");
            sb.AppendLine();
            sb.AppendLine("【确认与完成】");
            sb.AppendLine("1. 总结顺序：复述目标与要解决的问题 → 出实现路径图（含验收点与「你怎么测」表，并说明图写在哪个文件）→ 问用户确认。");
        } else {
            sb.AppendLine("【确认与完成】");
            sb.AppendLine("1. 总结顺序：复述目标与要解决的问题 → 给出文字版实施步骤（每步写明验收位置与你怎么测：原样可敲的命令 / 按钮或菜单名 / 连续动作步骤 + 预期结果）→ 问用户确认。");
        }

        sb.AppendLine("2. 用户确认（或按用户意见修改后再确认）后才算澄清完成；确认前不要开始动手实施。");
        sb.AppendLine("3. 完成后按下面的输出模板收尾。");
        sb.AppendLine();
    }

    /// <summary>Ask 模板 — 完成后输出完成标记 + 需求清单。</summary>
    private static void AppendAskTemplate(StringBuilder sb) {
        sb.AppendLine("【输出模板 · 需求清单】");
        sb.AppendLine($"用户确认后，输出「{ClarificationContract.DoneMarker}」标记，然后给出需求清单：目标、范围、交付物、验收标准，以及实现路径图所在文件与「你怎么测」表。");
        sb.AppendLine($"未确认前不要输出「{ClarificationContract.DoneMarker}」。");
    }

    /// <summary>GoalSpec 模板 — 6 字段收集，用户确认后输出 GoalSpec JSON 进入自主循环。</summary>
    private static void AppendGoalSpecTemplate(
        StringBuilder sb,
        bool includePathDiagram,
        string? initialHint,
        IReadOnlyList<string>? presetConstraints) {
        sb.AppendLine("【输出模板 · GoalSpec】");
        sb.AppendLine("你需要向用户收集目标规格（GoalSpec），逐个询问以下 6 个字段。");
        sb.AppendLine("每问完一个字段，等待用户回答后再问下一个；所有字段收集完成后，按【确认与完成】先复述再出图，用户确认后才输出 JSON。");
        sb.AppendLine();
        sb.AppendLine("## 字段说明");
        sb.AppendLine();
        sb.AppendLine("1. **目标 (Outcome)**：最终要达成的具体状态，最好有数字指标，如 p95 延迟降到 120ms 以下");
        sb.AppendLine("2. **验证方式 (Verification)**：用什么命令或指标来证明完成，如 `npm test` 必须全通过");
        sb.AppendLine("3. **硬性约束 (Constraints)**：整个过程中绝不能打破的底线，如不能改 `auth` 目录外的文件");
        sb.AppendLine("4. **工作边界 (Boundaries)**：允许修改的文件或工具范围");
        sb.AppendLine("5. **迭代与记录 (IterationLog)**：每次尝试后记录改动和结果（如更新 `EXPERIMENTS.md`）");
        sb.AppendLine("6. **失败熔断 (FailureCircuit)**：如果遇到特定障碍无法推进，请停止并报告已尝试的路径和原因");
        sb.AppendLine();
        sb.AppendLine("## JSON Schema");
        sb.AppendLine();
        sb.AppendLine("用户确认你的复述与实现路径图后，输出以下格式的 JSON：");
        sb.AppendLine();
        sb.AppendLine("```json");
        sb.AppendLine(RelaxedJsonSerializer.Serialize(new GoalSpec {
            Outcome = "<达成状态，含数字指标>",
            Verification = "<验证命令或指标>",
            Constraints = "<不可打破的底线>",
            Boundaries = "<允许修改的范围>",
            IterationLog = "<尝试后记录的改动与结果>",
            FailureCircuit = "<停止并报告的障碍条件>"
        }, GoalSpecJsonContext.Default));
        sb.AppendLine("```");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(initialHint)) {
            sb.AppendLine("## 用户初始目标提示");
            sb.AppendLine();
            sb.AppendLine(initialHint);
            sb.AppendLine("请据此向用户细化询问各字段。");
            sb.AppendLine();
        }

        if (presetConstraints is { Count: > 0 }) {
            sb.AppendLine("## 预填约束");
            sb.AppendLine();
            sb.AppendLine("已知约束：");
            foreach (var c in presetConstraints) {
                sb.AppendLine($"- {c}");
            }
            sb.AppendLine("这些约束已预填，询问 Constraints 字段时可确认或补充。");
            sb.AppendLine();
        }

        sb.AppendLine("## 执行流程");
        sb.AppendLine();
        sb.AppendLine("1. 逐个向用户询问上述字段");
        sb.AppendLine("2. 收集完所有字段后，先复述目标与要解决的问题，请用户确认或纠正");
        sb.AppendLine(includePathDiagram
            ? "3. 出实现路径图（标注验收位置 + 「你怎么测」表），等用户确认或按意见改图后再确认"
            : "3. 给出文字版实施步骤与每步的验收办法，等用户确认");
        sb.AppendLine("4. 用户确认后，输出 JSON（这一步等价于 /ask 的「【需求已明确】」完成标记：确认前不得输出 JSON）");
        sb.AppendLine("5. 以此 JSON 作为目标规格，开始自主工作以达成目标");
    }
}