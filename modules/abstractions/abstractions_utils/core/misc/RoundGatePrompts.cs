namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 轮次闸门提示词目录 — tool 结果的注入文本与运行时阻断消息的唯一数据源。
/// <para>选项编号与 <see cref="RoundGateChoice"/> 一一对应；新增/调整选项只需改这里。</para>
/// </summary>
public static class RoundGatePrompts {
    /// <summary>每轮强制三问 — 防"假进展"的通用护栏（答不出 1 视为空转）。</summary>
    public const string EvidenceGuardrail = """
        【每轮必答三问（防假进展）】
        1) 本轮产出的可验证证据是什么（命令输出 / 文件片段 / 测试结果 / 真实运行输出）？
        2) 距离"原始需求逐条满足"还差什么？
        3) 下一轮的具体动作是什么？
        禁止把"思考过程、计划描述、承诺话术"当作证据；答不出第 1 问即为空转，闸门不放行。
        调用 round_gate 时用 evidence 参数提交第 1 问的证据摘要（可为空，但空则累计空转 2 轮触发强制重规划）。
        """;

    /// <summary>选项 1 直接继续 — 有明确下一步动作。</summary>
    public const string Continue = """
        【闸门 · 1 直接继续】继续执行当前任务，禁止总结、禁止重新规划、禁止等待用户确认。
        直接调用下一个工具或编辑文件推进；每完成一项再考虑是否收尾。
        """;

    /// <summary>选项 2 TODO 继续 — 有未关闭清单项。</summary>
    public const string NextTodo = """
        【闸门 · 2 TODO 继续】读取任务文档/TODO 列表，定位下一项未完成项：
        1) 将该项标记为进行中；
        2) 立即执行，不得跳过；
        3) 完成后更新任务文档（勾选 + 写入验证证据）。
        每一项都必须绑定验收标准；全部关闭后改选 3 自验，而不是继续留在此项。
        """;

    /// <summary>选项 3 自验 — 自我阶段性验收，逐条对照原始需求。</summary>
    public const string SelfAccept = """
        【闸门 · 3 自验】对已有产出做自我阶段性验收（不是"我觉得差不多"）：
        1) 逐条列出原始需求条目 → 是否满足 → 核验证据（命令/文件/测试/真实运行输出）；
        2) 必须项全满足才算通过，通过时下一次调用传 verdict=pass；
        3) 有不满足项必须传 verdict=fail，并列出不满足清单，下一轮选 8 回退修正；
        4) ⛔ 禁止用宽松自验替代真实运行验收；需要用户亲自确认的项留给 4 用户验收。
        """;

    /// <summary>选项 4 用户验收 — 高风险/歧义/主观项移交用户。</summary>
    public const string UserAccept = """
        【闸门 · 4 用户验收】把需要用户确认的项移交用户（本轮可收尾，等待用户回复）：
        1) 列出"待用户验收"清单，逐项写操作步骤 + 预期结果，前缀 ○；
        2) 高风险 / 破坏性 / 主观审美 / 歧义需求项必须在此移交，不得自行判定通过；
        3) 用户回复后再继续，通过则下一轮可选 5 完成。
        """;

    /// <summary>选项 5 完成 — 终验通过后的完成出口。</summary>
    public const string Done = """
        【闸门 · 5 完成】终验出口，只有全部满足才允许选本项：
        1) 第一层 自验报告：本会话已有 3 自验且 verdict=pass，需求逐条有产出与证据；
        2) 第二层 自动核查：无未关闭 TODO、无待返工缺陷、无触发中的熔断项；
        3) 第三层 用户终验：高风险/主观项必须已通过 4 用户验收移交（严格模式 JCC_ROUND_GATE_STRICT=1 强制）。
        "做完"= 原始需求逐条有产出且通过终验，不是"我觉得差不多"。
        收尾总结必须写：完成了什么、验收证据在哪、还有哪些 ○ 待用户验收项。
        收尾总结还必须诚实回答两项状态，不得用"应该/大概"含糊：
          ① 接线状态：功能是否已接入真实调用链（装配点 / DI / CI 门禁 / 用户入口），哪些部分只写了代码而未接线；
          ② 真机验收状态：是否已在真实入口执行开关「关 → 开」二值验收并对比两次原样输出/截图；未验收的项必须明说并列为 ○ 待用户验收，禁止用单元测试代替真机验收。
        4) 交付流程（有 git 仓库时按顺序做）：
           a. 先提交并推送到功能分支（禁止 force push 到 main/master）；
           b. 用 gh / jcc gh 创建 PR，目标 main，启用 auto-merge（squash），创建后用 pr checks 守 CI；
           c. 提 PR 前先确认凭证（gh auth status / 可用 token）；若缺少 git 凭证、无 push 权限或没有 remote，
              **放弃创建 PR**，不得反复重试或改走其它通道；
              在最终总结里明确报告："未创建 PR + 具体原因 + 已完成到哪一步（本地提交/分支/未推送）"，
              并给出用户补好凭证后可执行的下一条命令。
        """;

    /// <summary>选项 6 等候后台 — 有真实后台句柄。</summary>
    public const string AwaitBackground = """
        【闸门 · 6 等候后台】本轮挂起，等待真实后台信号：
        1) 写明句柄标识（后台任务 id / 回调名 / 等待的资源）与预期返回什么；
        2) 禁止把"没有句柄的空等"当作挂起——那属于 0 阻塞上报或 7 重新规划；
        3) 信号到达后的下一轮必须选 3 自验，把后台结果当作验收证据；
        4) 托管任务显示"仍在运行 / 重试中第 N 次"是正常状态：瞬态失败（网络抖动/5xx/限流）由托管层自动重试，任务保持运行；不要重发同一调用、不要反复轮询 tool_task_output、不要 tool_task_cancel 取消重试中的任务——终态（成功或重试耗尽）的完成通知才是结论。
        """;

    /// <summary>选项 7 重新规划 — 路线错/卡死/原计划失效。</summary>
    public const string Replan = """
        【闸门 · 7 重新规划】暂停执行，进入重规划。输出：
        ① 原计划哪一步失效了、证据是什么；
        ② 卡点是信息缺失 / 工具缺失 / 方案错误中的哪一类；
        ③ 新计划（≤5 步），每步标明验收方式；
        ④ 新旧计划差异一句话。
        重规划后本轮不执行，下一轮按新计划走"1 直接继续"。
        约束：同一任务重规划超过 2 次 → 强制转 10 求助/升级。
        """;

    /// <summary>选项 8 回退/修正 — 上轮产出有缺陷需返工。</summary>
    public const string Rework = """
        【闸门 · 8 回退/修正】指出需返工的具体产出与缺陷（引用文件/片段/测试失败输出），用 subject 标注缺陷标识。
        给出：缺陷根因、修正范围（只改这些）、回归验证方式。
        修正后必须重跑 3 自验，不得直接转 5 完成。
        约束：同一缺陷返工超过 2 次 → 强制转 7 重新规划（怀疑方案本身有问题）。
        """;

    /// <summary>选项 9 降级交付 — 无法全做完但可交付可用子集。</summary>
    public const string Degrade = """
        【闸门 · 9 降级交付】声明无法完整交付，必须给出：
        ① 已完成且可用的部分（附证据）；
        ② 未完成部分及原因（能力 / 信息 / 时间 / 风险）；
        ③ 取舍类型：临时降级（后续可补齐）还是永久裁剪（需求变更），并给补齐成本；
        ④ 降级方案对用户的实际影响；
        ⑤ 补齐所需的下一步。
        禁止把"没做"包装成"降级"——降级必须是可用子集，且必须先经 4 用户验收移交。
        """;

    /// <summary>选项 10 求助/升级 — 缺工具/权限/信息。</summary>
    public const string Escalate = """
        【闸门 · 10 求助/升级】列清：已尝试的方案及各自失败证据、当前精确卡点、
        需要的人/工具/权限/信息（具体到可执行）、拿到后立即执行的下一步。
        一次只提一个最关键请求。
        约束：不得用此出口逃避可自行解决的困难（可解却求助 = 摆烂）。
        """;

    /// <summary>选项 11 放弃（失败终止）— 承认失败并停止投入。</summary>
    public const string Abandon = """
        【闸门 · 11 放弃（失败终止）】承认本次任务失败，停止继续投入。必须写全失败报告：
        ① 失败现象与证据（测试输出 / 运行报错 / 明确不满足的需求条目）；
        ② 已尝试的每条路径及各自失败证据（禁止只说"试过了"）；
        ③ 根因判断：能力不足 / 信息缺失 / 权限缺失 / 方案本身不成立，属于哪一类；
        ④ 残留影响：已改动文件、未完成需求、可能的风险；
        ⑤ 可续做建议：换方案 / 换环境 / 换人各自需要什么。
        禁止把"没做、不会做、不想做"包装成失败放弃；本项只在本会话已有 3 verdict=fail 记录时可用。
        """;

    /// <summary>选项 0 阻塞上报 — 缺用户输入才能继续（隐式出口）。</summary>
    public const string BlockedReport = """
        【闸门 · 0 阻塞上报（隐式出口）】缺少只有用户能提供的输入，本轮直接停下并上报：
        1) 明确缺什么（参数 / 需求选择 / 用户决策 / 凭据）；
        2) 说明已做到哪一步、拿到输入后的下一步动作；
        3) 卡点信息必须只在用户手里——若模型/工具/权限能解决，应选 10 求助/升级而非本项。
        """;

    /// <summary>全部选项一览（阻断消息与系统提示共用）。</summary>
    public const string AllOptions = """
        0 阻塞上报（隐式出口） / 1 直接继续 / 2 TODO 继续 / 3 自验 / 4 用户验收 / 5 完成 /
        6 等候后台 / 7 重新规划 / 8 回退修正 / 9 降级交付 / 10 求助升级 / 11 放弃（失败终止）
        """;

    /// <summary>取某个选项对应的注入文本。</summary>
    /// <param name="choice">闸门选项。</param>
    /// <returns>该选项的注入提示词。</returns>
    public static string ForChoice(RoundGateChoice choice) => choice switch {
        RoundGateChoice.BlockedReport => BlockedReport,
        RoundGateChoice.Continue => Continue,
        RoundGateChoice.NextTodo => NextTodo,
        RoundGateChoice.SelfAccept => SelfAccept,
        RoundGateChoice.UserAccept => UserAccept,
        RoundGateChoice.Done => Done,
        RoundGateChoice.AwaitBackground => AwaitBackground,
        RoundGateChoice.Replan => Replan,
        RoundGateChoice.Rework => Rework,
        RoundGateChoice.Degrade => Degrade,
        RoundGateChoice.Escalate => Escalate,
        RoundGateChoice.Abandon => Abandon,
        _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "未知的轮次闸门选项")
    };

    /// <summary>
    /// 构建本轮状态机提示 — 追加到闸门工具结果，告知推荐项、备选、申诉与熔断状态。
    /// </summary>
    /// <param name="step">本轮闸门状态快照。</param>
    /// <returns>状态提示文本。</returns>
    public static string BuildStateAdvisory(RoundGateStep step) {
        var alternatives = step.Recommendation.Alternatives.Count == 0
            ? "（无）"
            : string.Join(" / ", step.Recommendation.Alternatives.Select(RoundGatePolicy.Describe));

        var lines = new List<string> {
            $"【闸门 · 状态机】推荐下一轮：{RoundGatePolicy.Describe(step.Recommendation.Choice)} —— {step.Recommendation.Reason}",
            $"备选：{alternatives}",
        };

        if (step.IsAppeal)
            lines.Add($"你的实选（{RoundGatePolicy.Describe(step.Choice)}）偏离推荐：已记申诉 1 次（上限 {RoundGateSession.MaxAppealStreak} 次，可在 note 写明理由）。");

        if (step.AppealLocked)
            lines.Add("⛔ 申诉已达上限：后续必须按推荐路径执行，闸门不再放行偏离选择。");

        if (step.Fuse is { } fuse)
            lines.Add($"⛔ 熔断生效：{fuse.Reason} —— 强制转 {RoundGatePolicy.Describe(fuse.ForcedChoice)}，不得自行绕过。");

        if (step.Review is { } review) {
            lines.Add($"【审核收敛】失败轮 {review.ReviewRounds}/{ReviewWorkflowSession.MaxReviewRounds}｜连续 clean {review.CleanRounds}/{ReviewWorkflowSession.CleanRoundsToConverge}｜churn {review.ChurnCount}/{ReviewWorkflowSession.MaxChurn}｜重复 {review.FindingRepeats}｜存量 {review.PreExistingCount}｜nit {review.NitCount}");
            if (review.WorkflowStatus is { Length: > 0 } workflowStatus)
                lines.Add(review.WorkflowStatus);
            if (review.LedgerSummary.Length > 0)
                lines.Add($"账本：{review.LedgerSummary}");
            if (review.PassRejectReason is { Length: > 0 } rejectReason)
                lines.Add($"⛔ {rejectReason}");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// 审核收敛护栏的调用补充说明 — 仅在 JCC_REVIEW_CONVERGENCE 开启时追加到 choice=3/8/5 的工具结果。
    /// </summary>
    public const string ReviewConvergenceAddendum = """
        【审核收敛参数】审核类调用（3 自验 / 8 返工 / 5 完成）额外约定：
        - defect_class: 缺陷类列表，形如 "boundary:blocker,doc-typo:nit"（逗号分隔；省略 severity 用 defect_severity，缺省 major）；
          同轮按类一次修完全类实例，不逐条来回。
        - finding_origin: introduced（默认，本轮改动引入）| pre_existing（首轮前就存在的存量，单列留档、不阻塞本轮通过）。
        - defect_severity: blocker | major（默认）| nit。
        - sources: 发现来源金鱼节点 id（逗号分隔：3 条档如 "correctness,contract"，1 条档 "goldfish"），供账本记录 Sources。
        - 8 返工必须填 defect_class；3 verdict=fail 必须列清本轮的 defect_class；pass 前须有本轮已完成的审核鱼群且无未关闭 blocker/major。
        - 5 完成前须连续 2 个 clean round（Converged）；审核失败轮达到 3 或 churn 达到 1 强制转 7 重新规划（或 10 求助）。
        """;

    /// <summary>
    /// 构建"8 返工缺少 defect_class"的诱导式报错（JCC_REVIEW_CONVERGENCE 开启时必填）。
    /// </summary>
    /// <returns>报错文本。</returns>
    public static string BuildMissingDefectClassMessage() => $"""
        {RoundGatePolicy.ToolName} 参数错误: choice=8 回退/修正缺少 defect_class。
        原因: 返工必须按「类」归并计数（同一类一次修完所有实例）；只写自由文本 subject 无法防换名绕过。
        必填格式: defect_class="类:severity,类:severity"（severity 可省，缺省用 defect_severity 或 major）。
        正确写法: {RoundGatePolicy.ToolName}(choice=8, defect_class="boundary:blocker,doc-typo:nit", subject="边界处理", evidence="…")。
        """;

    /// <summary>
    /// 构建非法 finding_origin 的报错。
    /// </summary>
    /// <param name="raw">收到的非法值。</param>
    /// <returns>报错文本。</returns>
    public static string BuildInvalidOriginMessage(string? raw) {
        var shown = string.IsNullOrWhiteSpace(raw) ? "未提供" : raw;
        return $"""
            {RoundGatePolicy.ToolName} 参数错误: finding_origin={shown} 不合法。
            允许值: introduced（默认，本轮改动引入）/ pre_existing（存量问题，单列留档不阻塞通过）。
            """;
    }

    /// <summary>
    /// 构建非法 defect_severity 的报错。
    /// </summary>
    /// <param name="raw">收到的非法值。</param>
    /// <returns>报错文本。</returns>
    public static string BuildInvalidSeverityMessage(string? raw) {
        var shown = string.IsNullOrWhiteSpace(raw) ? "未提供" : raw;
        return $"""
            {RoundGatePolicy.ToolName} 参数错误: defect_severity={shown} 不合法。
            允许值: blocker（阻断）/ major（默认）/ nit（提示，不阻塞 clean round）。
            """;
    }

    /// <summary>
    /// 构建"未过闸门/未过终验就收尾"的阻断消息 — 由运行时注入上下文并继续循环。
    /// </summary>
    /// <param name="rejection">当前是第几次拦截（从 1 开始）。</param>
    /// <param name="maxRejections">拦截上限；≤0 表示不限制。</param>
    /// <param name="reason">本次拦截原因（来自 <see cref="RoundGateSession.EvaluateStop"/>）。</param>
    /// <param name="recommendation">当前推荐选项与备选。</param>
    /// <returns>阻断消息文本。</returns>
    public static string BuildStopBlockedMessage(
        int rejection, int maxRejections, string reason, RoundGateRecommendation recommendation) {
        var limitText = maxRejections <= 0 ? "本会话不限制拦截次数" : $"最多 {maxRejections} 次";
        var alternatives = recommendation.Alternatives.Count == 0
            ? "（无）"
            : string.Join(" / ", recommendation.Alternatives.Select(RoundGatePolicy.Describe));

        return $"""
            ⛔ 收尾被拦截（第 {rejection} 次，{limitText}）：{reason}
            调用 {RoundGatePolicy.ToolName} 选择下一步（各选项含义见工具描述）；产出要先过 3 自验（verdict=pass）才能选 5 完成。
            推荐：{RoundGatePolicy.Describe(recommendation.Choice)} —— {recommendation.Reason}（备选：{alternatives}）
            """;
    }

    /// <summary>
    /// 构建非法选项的报错 — 解释原因、允许值与正确写法（诱导式报错）。
    /// </summary>
    /// <param name="choice">收到的非法值。</param>
    /// <returns>报错文本。</returns>
    public static string BuildInvalidChoiceMessage(int choice) => $"""
        {RoundGatePolicy.ToolName} 参数错误: choice={choice} 不在允许范围。
        原因: 只接受 0~11 的终点选项（0 为隐式出口"阻塞上报"，11 为"放弃/失败终止"）。
        允许值: {AllOptions}
        正确写法: {RoundGatePolicy.ToolName}(choice=1) 直接继续；choice=3 verdict="pass" 自验通过；choice=5 完成（需先自验通过）。
        """;

    /// <summary>
    /// 构建自验结论缺失/非法的报错 — choice=3 必须声明 verdict。
    /// </summary>
    /// <param name="rawVerdict">收到的非法值。</param>
    /// <returns>报错文本。</returns>
    public static string BuildInvalidVerdictMessage(string? rawVerdict) {
        var shown = string.IsNullOrWhiteSpace(rawVerdict) ? "未提供" : rawVerdict;

        return $"""
            {RoundGatePolicy.ToolName} 参数错误: verdict={shown} 不是合法的自验结论。
            原因: choice=3 自验必须声明结论，闸门据此决定冲突是"8 回退"还是"5 完成"。
            允许值: pass（通过）/ fail（不通过）。
            正确写法: {RoundGatePolicy.ToolName}(choice=3, verdict="pass", evidence="dotnet test 全绿")。
            """;
    }

    /// <summary>
    /// 构建"放弃未写失败报告"的报错 — choice=11 必须写清失败原因与残留影响。
    /// </summary>
    /// <returns>报错文本。</returns>
    public static string BuildAbandonNoteRequiredMessage() => $"""
        {RoundGatePolicy.ToolName} 参数错误: choice=11 放弃缺少 note（失败报告）。
        原因: 放弃是失败终止，必须让用户看懂失败在哪、试过什么、留下什么，不能只丢一句"做不了"。
        必填内容: 失败证据 / 已试路径 / 根因类别 / 残留影响 / 可续做建议。
        正确写法: {RoundGatePolicy.ToolName}(choice=11, note="失败证据=…；已试=…；根因=…；残留=…；建议=…", evidence="测试输出片段")。
        """;

    /// <summary>
    /// 构建"无句柄空等"的报错 — choice=6 必须有运行中的后台句柄（ADR 0198）。
    /// </summary>
    /// <returns>报错文本。</returns>
    public static string BuildAwaitWithoutHandleMessage() => $"""
        {RoundGatePolicy.ToolName} 参数错误: choice=6 等候后台被拒 —— 当前没有任何运行中的后台句柄
        （shell 后台任务 / 托管工具任务 / 后台子代理），空等没有唤醒来源，本轮结束将永远等不回来。
        原因: 6 是"挂起等信号"出口，信号必须来自真实任务。
        改选建议: 0 阻塞上报（需要用户给信息）/ 7 重新规划（路线要调整）/ 1 直接继续（还有可做的事）；
        或者先用 run_in_background / agent 启动后台任务，再选 6。
        """;

    /// <summary>
    /// 构建"点名句柄不存在"的报错（DSG058 §3.5）— 点名了就必须真实在跑；
    /// 拒绝文本同时是"多个后台等候"的正确答案：列出当前在跑句柄与目标，让模型改选而不是猜。
    /// </summary>
    /// <param name="unmatched">证据中点名但不在运行的句柄。</param>
    /// <param name="running">当前全部运行中句柄（按目标分组顺序）。</param>
    /// <returns>报错文本。</returns>
    public static string BuildAwaitHandleMismatchMessage(
        IReadOnlyList<string> unmatched, IReadOnlyList<RunningHandle> running) {
        var named = string.Join("、", unmatched);
        var builder = new StringBuilder();
        builder.AppendLine($"{RoundGatePolicy.ToolName} 参数错误: choice=6 点名的后台句柄不在运行中 —— {named}");
        builder.AppendLine("原因: 挂起只能等真实存在的句柄；写错 id 会等一个永远不来的信号。");
        builder.AppendLine("当前运行中（按目标分组）：");
        foreach (var handle in running) {
            var duplicate = handle.SameTargetCount > 1 ? $"（同目标 {handle.SameTargetCount} 路，可关/替/留）" : string.Empty;
            builder.AppendLine($"- {handle.Subject}：{handle.Handle} 已等 {handle.ElapsedText}{duplicate}");
        }
        if (running.Count == 0)
            builder.AppendLine("-（无）");
        builder.AppendLine("正确写法: 从上表复制一个真实句柄重试；同一目标多路＝重复观测（结果相同），可关掉多余、用较晚发起的一路顶替旧的、或都留；确实没有可等任务时改选 0 / 7 / 1。");
        return builder.ToString();
    }
}
