namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// Bash 防御服务 — 薄编排层，注入各 node，适配 node 到 <see cref="BashDefenseStepAsync"/>。
/// <para>
/// 一切皆为 node/插件（ADR 0104）：每个 node 是独立公共对象，可被任意工具注入使用。
/// 本服务职责：① 注入 node ② 将 node 结果包装为 ToolResult + 诊断 ③ 提供 Begin() 入口。
/// </para>
/// <para>
/// TASK100：步骤顺序与开关改由 profile 消费点 <c>bash-defense-chain</c> 决定（contract: guard），
/// 调用方不再自己 <c>.Then(...)</c> 拼链 —— 拼链等于把顺序写死在代码里，改顺序要重编译。
/// <code>
/// var rejection = await _bashDefenseService.ExecuteChainAsync(
///     command, workDir, shellKind, confirmMode, confirmedCmd, argvHash, ct);
/// </code>
/// </para>
/// </summary>
public sealed class BashDefenseService {
    private readonly DangerousCommandNode _dangerousCommandNode;
    private readonly RetainedDeviceNode _retainedDeviceNode;
    private readonly ArgvHashNode _argvHashNode;
    private readonly RedirectWhitelistNode _redirectWhitelistNode;
    private readonly StrictParseNode _strictParseNode;
    private readonly GitPushCiGuardNode _gitPushCiGuardNode;
    private readonly DeletionConfirmNode? _deletionConfirmNode;
    private readonly Dictionary<string, BashDefenseStepAsync> _stepById;
    private readonly BashDefenseStepAsync[] _chain;

    /// <summary>Bash 防御步骤链在 profile 中的消费点 ID（contract: guard）。</summary>
    public const string ConsumerId = "bash-defense-chain";

    /// <summary>
    /// 无 profile 时的默认步骤顺序（与历史上硬编码的 <c>.Then(...)</c> 顺序逐字一致）。
    /// </summary>
    private static readonly string[] DefaultStepOrder = [
        "dangerous-command",
        "strict-parse",
        "retained-device",
        "redirect-whitelist",
        "git-push-ci-guard",
        "deletion-confirm",
        "argv-hash"
    ];

    /// <summary>
    /// 构造 Bash 防御服务
    /// </summary>
    /// <param name="dangerousCommandNode">危险命令检测 node</param>
    /// <param name="retainedDeviceNode">保留设备名检测 node</param>
    /// <param name="argvHashNode">argv hash 校验 node</param>
    /// <param name="redirectWhitelistNode">重定向白名单 node</param>
    /// <param name="strictParseNode">严格解析检测 node</param>
    /// <param name="gitPushCiGuardNode">git push CI 守卫 node（push 前查 CI 是否在跑）</param>
    /// <param name="deletionConfirmNode">删除二阶段确认 node（null 时本步骤降级为放行，测试/旧装配兼容）</param>
    /// <param name="profiles">Profile 管理器；顺序与开关的唯一来源，为 null 时用 <see cref="DefaultStepOrder"/></param>
    public BashDefenseService(
        DangerousCommandNode dangerousCommandNode,
        RetainedDeviceNode retainedDeviceNode,
        ArgvHashNode argvHashNode,
        RedirectWhitelistNode redirectWhitelistNode,
        StrictParseNode strictParseNode,
        GitPushCiGuardNode gitPushCiGuardNode,
        DeletionConfirmNode? deletionConfirmNode = null,
        JoinCode.Abstractions.Composition.IProfileManager? profiles = null) {
        _dangerousCommandNode = dangerousCommandNode ?? throw new ArgumentNullException(nameof(dangerousCommandNode));
        _retainedDeviceNode = retainedDeviceNode ?? throw new ArgumentNullException(nameof(retainedDeviceNode));
        _argvHashNode = argvHashNode ?? throw new ArgumentNullException(nameof(argvHashNode));
        _redirectWhitelistNode = redirectWhitelistNode ?? throw new ArgumentNullException(nameof(redirectWhitelistNode));
        _strictParseNode = strictParseNode ?? throw new ArgumentNullException(nameof(strictParseNode));
        _gitPushCiGuardNode = gitPushCiGuardNode ?? throw new ArgumentNullException(nameof(gitPushCiGuardNode));
        _deletionConfirmNode = deletionConfirmNode;

        _stepById = new Dictionary<string, BashDefenseStepAsync>(StringComparer.Ordinal) {
            ["dangerous-command"] = CheckDangerousCommand,
            ["strict-parse"] = StrictParse,
            ["retained-device"] = CheckRetainedDevice,
            ["redirect-whitelist"] = CheckRedirectWhitelist,
            ["git-push-ci-guard"] = CheckGitPushCiGuard,
            ["deletion-confirm"] = CheckDeletionConfirm,
            ["argv-hash"] = RequireArgvHash
        };
        _chain = OrderChain(_stepById, profiles);
    }

    /// <summary>
    /// 按 profile 消费点排序防御步骤 — 顺序、增删都由 <c>profiles/*.yaml</c> 决定，不再写死在调用方。
    /// </summary>
    /// <param name="stepById">节点 ID → 步骤委托</param>
    /// <param name="profiles">Profile 管理器</param>
    /// <returns>排好序的步骤委托</returns>
    private static BashDefenseStepAsync[] OrderChain(
        Dictionary<string, BashDefenseStepAsync> stepById,
        JoinCode.Abstractions.Composition.IProfileManager? profiles) {
        var items = DefaultStepOrder
            .Where(stepById.ContainsKey)
            .Select(id => new StepEntry(id, stepById[id]))
            .ToArray();

        var ordered = JoinCode.Abstractions.Composition.NodeChainOrder.Order(
            items,
            profiles,
            ConsumerId,
            static entry => JoinCode.Abstractions.Composition.NodeChainOrder.KebabToPascal(entry.Id),
            static _ => 0,
            "Bash 防御步骤");

        Diag.WriteLine($"[ORDER] {ConsumerId}: {string.Join(" > ", ordered.Select(static entry => entry.Id))}");
        return ordered.Select(static entry => entry.Run).ToArray();
    }

    /// <summary>
    /// 按节点 ID 取防御步骤 — 供节点工厂暴露，让每个步骤在 <c>--dump-nodes</c> 里可见。
    /// </summary>
    /// <param name="nodeId">节点 ID（kebab-case）</param>
    /// <returns>该节点的步骤委托</returns>
    public BashDefenseStepAsync StepOf(string nodeId) {
        ArgumentException.ThrowIfNullOrEmpty(nodeId);
        return _stepById.TryGetValue(nodeId, out var step)
            ? step
            : throw new InvalidOperationException(
                $"Bash 防御链没有节点 '{nodeId}'。已注册: {string.Join(", ", _stepById.Keys.Order(StringComparer.Ordinal))}。");
    }

    /// <summary>
    /// 按 profile 决定的顺序执行完整防御链 — 调用方不再自己 <c>.Then(...)</c> 拼链。
    /// </summary>
    /// <param name="command">原始命令字符串</param>
    /// <param name="workingDirectory">工作目录路径</param>
    /// <param name="shellKind">Shell 类型</param>
    /// <param name="confirmMode">确认模式</param>
    /// <param name="confirmedCommand">已确认命令（二次确认场景）</param>
    /// <param name="argvHash">argv hash（防意图反推）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝结果；全部通过时返回 null</returns>
    public async ValueTask<ToolResult?> ExecuteChainAsync(
        string command,
        string workingDirectory,
        SystemActuatorKind shellKind,
        GuardConfirmMode confirmMode,
        string? confirmedCommand,
        string? argvHash,
        CancellationToken ct) {
        var chain = Begin(command, workingDirectory, shellKind, confirmMode, confirmedCommand, argvHash);
        foreach (var step in _chain) {
            chain.Then(step);
        }
        var (_, rejection) = await chain.ExecuteAsync(ct).ConfigureAwait(false);
        return rejection;
    }

    /// <summary>节点 ID 与步骤委托的绑定项 — 让排序键与实现名取自同一处。</summary>
    /// <param name="id">节点 ID（kebab-case）</param>
    /// <param name="run">步骤委托</param>
    private sealed class StepEntry(string id, BashDefenseStepAsync run) {
        /// <summary>节点 ID（kebab-case）。</summary>
        public string Id { get; } = id;

        /// <summary>步骤委托。</summary>
        public BashDefenseStepAsync Run { get; } = run;
    }

    /// <summary>
    /// 开始构建 Bash 防御链。返回 <see cref="BashDefense"/> 构建器，链式追加防御步骤。
    /// </summary>
    /// <param name="command">原始命令字符串</param>
    /// <param name="workingDirectory">工作目录路径</param>
    /// <param name="shellKind">Shell 类型</param>
    /// <param name="confirmMode">确认模式（默认 None）</param>
    /// <param name="confirmedCommand">已确认命令（二次确认场景，默认 null）</param>
    /// <param name="argvHash">argv hash（防意图反推，默认 null）</param>
    /// <returns>Bash 防御链构建器</returns>
    public BashDefense Begin(
        string command,
        string workingDirectory,
        SystemActuatorKind shellKind,
        GuardConfirmMode confirmMode = GuardConfirmMode.None,
        string? confirmedCommand = null,
        string? argvHash = null)
        => BashDefense.Begin(command, workingDirectory, shellKind, confirmMode, confirmedCommand, argvHash);

    // ════════════════════════════════════════════════════════════════════
    //  防御步骤（委托各 node，适配 ToolResult）— 有名函数，非 lambda
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 危险命令检测 — 委托 <see cref="DangerousCommandNode"/>，分类命令危险等级，Dangerous 级直接拒绝。
    /// <para>
    /// MTP 扰动纵深防御约束第4条：Dangerous 级直接拒绝。
    /// 补 CommandInterceptionDispatcher 缺失：直接 git -c / git --exec-path 等命令在 Dispatcher 内被跳过。
    /// </para>
    /// </summary>
    /// <param name="ctx">Bash 防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> CheckDangerousCommand(BashDefenseContext ctx, CancellationToken ct) {
        var classification = _dangerousCommandNode.ClassifyDangerous(ctx.CurrentCommand);
        if (classification is null)
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildDangerousCommandRejectedDiagnostic(classification, ctx.CurrentCommand);
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 严格解析检测 — 委托 <see cref="StrictParseNode"/>，检测未闭合引号。
    /// <para>
    /// MTP 扰动纵深防御约束第2条：结构化解析是承重墙，引号不配对直接拒绝。
    /// </para>
    /// </summary>
    /// <param name="ctx">Bash 防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> StrictParse(BashDefenseContext ctx, CancellationToken ct) {
        var unmatchedQuote = _strictParseNode.FindUnmatchedQuote(ctx.CurrentCommand.AsSpan());
        if (unmatchedQuote is null)
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildUnmatchedQuoteDiagnostic(unmatchedQuote.Value, ctx.CurrentCommand);
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 保留设备名检测 — 委托 <see cref="RetainedDeviceNode"/>，检测到重定向到保留设备名构建拒绝诊断。
    /// <para>
    /// 拒绝消息封死替代路径（MTP 扰动纵深防御约束第5条）：
    /// <list type="bullet">
    /// <item>显式列出同类禁止写法（&gt;NUL / &gt;nul. / &gt;con）</item>
    /// <item>提示疑似 MTP 扰动，建议丢弃当前命令完整重新生成</item>
    /// <item>不在错误字符串上局部修补（约束第1条）</item>
    /// </list>
    /// </para>
    /// </summary>
    /// <param name="ctx">Bash 防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> CheckRetainedDevice(BashDefenseContext ctx, CancellationToken ct) {
        var deviceName = _retainedDeviceNode.FindRetainedDevice(ctx.CurrentCommand);
        if (deviceName is null)
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildRetainedDeviceRejectedDiagnostic(deviceName);
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// 删除确认 — 委托 <see cref="DeletionConfirmNode"/>。
    /// <para>
    /// 任何删除命令带嫌疑（非空 / 容量超阈 / 递归强制 / 路径截断 / 祖先 / 不可核验）时，
    /// 第一轮回显容量事实 + 确认码；hash 只防漂移，最终必须由人类 Ask 授权（TASK265 / ADR 0214）。
    /// node 未注入（旧装配/测试）时直接放行。
    /// </para>
    /// </summary>
    public ValueTask<ToolResult?> CheckDeletionConfirm(BashDefenseContext ctx, CancellationToken ct) {
        if (_deletionConfirmNode is null)
            return ValueTask.FromResult<ToolResult?>(null);

        if (!_deletionConfirmNode.TryEvaluate(
                ctx.CurrentCommand,
                ctx.WorkingDirectory,
                ctx.ConfirmedCommand,
                ctx.ArgvHash,
                out var rejection))
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = ToolDiagnostic.Create(
            "JCC9012",
            rejection,
            "删除确认", DeletionConfirmNode.ConfirmReason,
            rejection.Contains("硬闸阻断", StringComparison.Ordinal)
                ? "硬闸不可由 AI 确认：先让用户看解析后事实；未超硬阈的改用 delete_path 默认软删除，已超硬阈由用户手动执行。"
                : "在 Ask 模式由用户确认后重试；hash 只防漂移，不能替代人类授权；或改用 delete_path。");
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error()
                .WithText(rejection)
                // 「等待确认」不是失败：标成 permission_required 后，终端渲染与崩溃快照都按预期结果处理
                .WithErrorType(ToolErrorType.PermissionRequired, ToolErrorCode.PermissionRequiredPendingConfirmation)
                .WithDiagnostic(diag)
                .Build());
    }

    /// <summary>
    /// argv hash 二次确认 — 委托 <see cref="ArgvHashNode"/>，防意图反推（约束第9条）。
    /// <para>
    /// 三阶段逻辑：
    /// <list type="number">
    /// <item>未开启 AntiCharLossConfirm 模式 → 直接通过</item>
    /// <item>第一轮（ConfirmedCommand 为 null）→ 拒绝，要求再次输入并回显 hash</item>
    /// <item>第二轮 → 校验命令匹配 + hash 匹配，任一不匹配拒绝</item>
    /// </list>
    /// </para>
    /// </summary>
    /// <param name="ctx">Bash 防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public ValueTask<ToolResult?> RequireArgvHash(BashDefenseContext ctx, CancellationToken ct) {
        if (ctx.ConfirmMode != GuardConfirmMode.AntiCharLossConfirm)
            return ValueTask.FromResult<ToolResult?>(null);

        if (ctx.ConfirmedCommand is null)
            return ValueTask.FromResult<ToolResult?>(BuildFirstRoundRejection(ctx.CurrentCommand));

        if (!string.Equals(ctx.ConfirmedCommand, ctx.CurrentCommand, StringComparison.Ordinal))
            return ValueTask.FromResult<ToolResult?>(BuildCommandMismatchRejection(ctx.ConfirmedCommand, ctx.CurrentCommand));

        if (!_argvHashNode.ValidateArgvHash(ctx.CurrentCommand, ctx.ArgvHash))
            return ValueTask.FromResult<ToolResult?>(BuildHashMismatchRejection(ctx.ArgvHash, _argvHashNode.ComputeArgvHash(ctx.CurrentCommand)));

        return ValueTask.FromResult<ToolResult?>(null);
    }

    /// <summary>
    /// 重定向白名单检测 — 委托 <see cref="RedirectWhitelistNode"/>，重定向目标必须在工作区内或 /dev/null。
    /// <para>
    /// MTP 扰动纵深防御约束第3条：重定向走白名单，不枚举危险名。
    /// 约束第8条：路径白名单在规范化之后判定。
    /// </para>
    /// </summary>
    /// <param name="ctx">Bash 防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>

    public ValueTask<ToolResult?> CheckRedirectWhitelist(BashDefenseContext ctx, CancellationToken ct) {
        var result = _redirectWhitelistNode.CheckWhitelist(ctx.CurrentCommand, ctx.WorkingDirectory);
        if (result.IsWhitelisted)
            return ValueTask.FromResult<ToolResult?>(null);

        var diag = BuildRedirectWhitelistRejectedDiagnostic(result.ViolatingTarget ?? "(未解析目标)", result.NormalizedTarget, ctx.WorkingDirectory);
        return ValueTask.FromResult<ToolResult?>(
            ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build());
    }

    /// <summary>
    /// git push CI 守卫 — 委托 <see cref="GitPushCiGuardNode"/>，检测 git push 时对应分支 CI 是否 in_progress。
    /// <para>
    /// 动机：cancel-in-progress: true 会取消正在跑的 CI run。AI 在 CI 运行期间 push 会浪费之前的运行时间。
    /// 拦截后提示 AI 请求用户确认，而非自动放行。
    /// </para>
    /// </summary>
    /// <param name="ctx">Bash 防御上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>拒绝诊断；通过时返回 null</returns>
    public async ValueTask<ToolResult?> CheckGitPushCiGuard(BashDefenseContext ctx, CancellationToken ct) {
        var result = await _gitPushCiGuardNode.CheckGitPushAsync(ctx.CurrentCommand, ctx.WorkingDirectory, ct).ConfigureAwait(false);
        if (result is null) return null;

        var diag = BuildGitPushCiRunningDiagnostic(result);
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    // ════════════════════════════════════════════════════════════════════
    //  诊断模板构建（封死替代路径 + MTP 扰动提示）
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 构建危险命令拒绝诊断 — Dangerous 级直接拒绝 + 封死替代路径 + 提示 MTP 扰动重生成。
    /// </summary>
    /// <param name="classification">危险分类结果</param>
    /// <param name="command">原始命令</param>
    /// <returns>拒绝诊断</returns>
    private static ToolDiagnostic BuildDangerousCommandRejectedDiagnostic(
        DangerClassificationResult classification, string command)
        => ToolDiagnostic.Create(
            "JCC9011",
            $"命令被分类为 Dangerous 级（直接拒绝）— {classification.Details ?? classification.RiskType.ToString()}" +
            $"\n\n原始命令：{command}" +
            $"\n\n✅ 推荐写法：移除危险参数，使用安全的等价命令" +
            $"\n❌ 禁止尝试：换用变体绕过 —— 全部会被拦截" +
            $"\n⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补",
            "风险类型", classification.RiskType.ToString(),
            "命令被分类为 Dangerous 级，直接拒绝。请移除危险参数或使用安全等价命令。");

    /// <summary>
    /// 构建 git push CI 在跑拒绝诊断 — 提示 AI 请求用户确认，而非自动 push。
    /// </summary>
    /// <param name="result">CI 守卫结果（分支+run 数量）</param>
    /// <returns>拒绝诊断</returns>
    private static ToolDiagnostic BuildGitPushCiRunningDiagnostic(GitPushCiGuardResult result)
        => ToolDiagnostic.Create(
            "JCC9009",
            $"git push 被拦截 — 分支 '{result.Branch}' 有 {result.RunCount} 个 CI run 正在进行中。" +
            $"\n仓库 ci.yml 配置了 cancel-in-progress: true，push 新 commit 会取消正在跑的 CI run，浪费之前的运行时间。" +
            (result.RunUrl is not null ? $"\n\n最新 run: {result.RunUrl}" : "") +
            $"\n\n✅ 推荐做法：等 CI 跑完后再 push，或用 gh run view 查看进度" +
            $"\n✅ 确认 push：如果确需强制 push，请请求用户确认（用户明确说可以 push 才继续）" +
            $"\n⚠️ 禁止自动 push：CI 运行期间 push 会导致 run 被取消",
            "分支", result.Branch,
            "git push 被拦截：CI 正在运行。请等 CI 跑完或请求用户确认后再 push。");

    /// <summary>
    /// 构建保留设备名拒绝诊断 — 封死替代路径 + 提示 MTP 扰动重生成。
    /// </summary>
    /// <param name="deviceName">检测到的保留设备名</param>
    /// <returns>拒绝诊断</returns>
    private static ToolDiagnostic BuildRetainedDeviceRejectedDiagnostic(string deviceName)
        => ToolDiagnostic.Create(
            "JCC9005",
            $"检测到重定向到 Windows 保留设备名 '{deviceName}' — 在 git bash 中会创建名为 '{deviceName}' 的文件，" +
            $"常规命令难以删除。" +
            $"\n\n✅ 推荐写法：> /dev/null（丢弃输出）或 touch {deviceName}（确需创建文件）" +
            $"\n❌ 禁止尝试：>NUL / >nul. / >con / 先建后删 —— 全部会被拦截" +
            $"\n⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补",
            "设备名", deviceName,
            "请改用 > /dev/null 丢弃输出，或使用 touch 创建文件。" +
            "禁止尝试 >NUL / >nul. / >con 等变体，全部会被拦截。" +
            "疑似 MTP 扰动时建议完整重新生成命令。");

    /// <summary>
    /// 构建第一轮拒绝诊断 — 要求再次输入并回显 argv hash。
    /// </summary>
    private ToolResult BuildFirstRoundRejection(string command) {
        var expectedHash = _argvHashNode.ComputeArgvHash(command);
        var diag = ToolDiagnostic.Create(
            "JCC9006",
            $"防丢字符二次确认 — MTP 加速推理可能丢字符/乱入字符导致命令变形。" +
            $"\n\n解析结果：{command}" +
            $"\n确认码：#{expectedHash}" +
            $"\n\n✅ 确认执行：再次输入完全相同的命令，并附带确认码 #{expectedHash}" +
            $"\n✅ 作废重发：直接输入新命令即可（将被视为新一轮首次确认，无需额外作废指令）" +
            $"\n⚠️ 确认码由命令解析结果计算得出，无法从意图反推。",
            "命令", command,
            "请再次输入同样命令并附带确认码以确认；或直接输入新命令作废当前命令（视为新一轮首次确认）。确认码由解析结果计算，防意图反推。");
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    /// <summary>
    /// 构建命令不匹配拒绝诊断 — 第二轮命令与第一轮不一致。
    /// </summary>
    private static ToolResult BuildCommandMismatchRejection(string confirmedCommand, string currentCommand) {
        var diag = ToolDiagnostic.Create(
            "JCC9007",
            $"二次确认命令不匹配 — 疑似 MTP 扰动导致命令变形。" +
            $"\n\n第一轮命令：{confirmedCommand}" +
            $"\n第二轮命令：{currentCommand}" +
            $"\n\n✅ 作废重发：直接输入新命令即可（将被视为新一轮首次确认，无需额外作废指令）" +
            $"\n⚠️ 不要在错误字符串上局部修补。",
            "第一轮", confirmedCommand,
            "两轮命令不一致。直接输入新命令作废当前命令（视为新一轮首次确认）。");
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    /// <summary>
    /// 构建 hash 不匹配拒绝诊断 — 防意图反推（约束第9条）。
    /// </summary>
    private static ToolResult BuildHashMismatchRejection(string? providedHash, string expectedHash) {
        var diag = ToolDiagnostic.Create(
            "JCC9008",
            $"确认码不匹配 — 防意图反推校验失败。" +
            $"\n\n提供的确认码：{providedHash ?? "(未提供)"}" +
            $"\n期望的确认码：#{expectedHash}" +
            $"\n\n✅ 作废重发：直接输入新命令即可（将被视为新一轮首次确认，无需额外作废指令）" +
            $"\n⚠️ 确认码由命令解析结果计算得出，不匹配说明命令在生成过程中被扰动。",
            "提供", providedHash ?? "(null)",
            "确认码不匹配。直接输入新命令作废当前命令（视为新一轮首次确认）。");
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    /// <summary>
    /// 构建重定向白名单拒绝诊断 — 封死替代路径 + 提示 MTP 扰动重生成。
    /// </summary>
    private static ToolDiagnostic BuildRedirectWhitelistRejectedDiagnostic(
        string violatingTarget, string? normalizedTarget, string workingDirectory)
        => ToolDiagnostic.Create(
            "JCC9009",
            $"重定向目标 '{violatingTarget}' 不在白名单内 — 只允许工作区路径或 /dev/null。" +
            (normalizedTarget is not null ? $"\n规范化后路径：{normalizedTarget}" : "") +
            $"\n工作目录：{workingDirectory}" +
            $"\n\n✅ 推荐写法：> /dev/null（丢弃输出）或 > ./output.txt（工作区内文件）" +
            $"\n❌ 禁止尝试：>../../etc/passwd / >$HOME/.bashrc / >nul —— 全部会被拦截" +
            $"\n⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补",
            "重定向目标", violatingTarget,
            "重定向目标必须在工作区内或 /dev/null。禁止重定向到工作区外路径或保留设备名。");

    /// <summary>
    /// 构建未闭合引号拒绝诊断 — 封死替代路径 + 提示 MTP 扰动重生成。
    /// </summary>
    /// <param name="quoteChar">未闭合的引号字符</param>
    /// <param name="command">原始命令</param>
    /// <returns>拒绝诊断</returns>
    private static ToolDiagnostic BuildUnmatchedQuoteDiagnostic(char quoteChar, string command)
        => ToolDiagnostic.Create(
            "JCC9010",
            $"检测到未闭合的引号 '{quoteChar}' — 命令解析失败，不进入下游执行。" +
            $"\n\n原始命令：{command}" +
            $"\n\n✅ 推荐写法：确保引号配对，如 echo \"hello\" 或 echo 'hello'" +
            $"\n❌ 禁止尝试：忽略引号不配对直接执行 —— 会导致参数解析错误" +
            $"\n⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补",
            "引号", quoteChar.ToString(),
            "请确保引号配对后重新执行。疑似 MTP 扰动时建议完整重新生成命令。");
}