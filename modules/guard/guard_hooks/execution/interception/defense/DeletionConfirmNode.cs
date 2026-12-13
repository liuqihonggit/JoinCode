namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 删除二阶段确认 node — 任何删除命令只要带有嫌疑信号（非空 / 容量超阈 / 递归强制 /
/// 路径截断 / 祖先关系 / 容量不可核验），第一轮拒绝并回显<see cref="DeletionFacts"/>客观事实 +
/// 确认码，要求 AI 原样重发命令并附 argv hash；第二轮逐字相等且 hash 匹配才放行（ADR 0211 §2.4）。
/// <para>
/// 与 ADR 0171 单次执行票据的区别：本 node 在 Bash 防御链内，不受票据短路；第二轮必须重新过链。
/// 与 ADR 0113 argv-hash node 的关系：复用 <see cref="ArgvHashNode"/> 的 hash 算法（防意图反推），
/// 但触发条件从「MTP 扰动开关」改为「删除嫌疑」，二者串联互不替代。
/// </para>
/// </summary>
public sealed class DeletionConfirmNode {
    private readonly IDeletionFactsProvider _facts;
    private readonly ArgvHashNode _argvHash;
    private readonly Func<bool> _isEnabled;
    private readonly long _cautionBytes;
    private readonly int _maxFiles;
    private readonly int _budgetMs;

    /// <summary>删除确认专用确认模式（审计区分用）。</summary>
    public const string ConfirmReason = "DeletionConfirm";

    /// <summary>默认容量软阈：1 MiB（超过即算容量嫌疑）。</summary>
    private const long DefaultCautionBytes = 1024 * 1024;
    private const int DefaultMaxFiles = 200_000;
    private const int DefaultBudgetMs = 1500;

    /// <summary>
    /// DI 友好构造 — 开关与阈值统一从 <see cref="JccFeatureFlags"/> / 环境变量读取（AGENTS §3.2-10）。
    /// </summary>
    public DeletionConfirmNode(IDeletionFactsProvider facts, ArgvHashNode argvHash)
        : this(facts, argvHash, static () => JccFeatureFlags.DeletionConfirmEnabled,
               ReadLong(JccEnvVar.DeletionCautionBytes.ToValue(), DefaultCautionBytes),
               ReadInt(JccEnvVar.DeletionScanMaxFiles.ToValue(), DefaultMaxFiles),
               ReadInt(JccEnvVar.DeletionScanBudgetMs.ToValue(), DefaultBudgetMs)) {
    }

    /// <summary>
    /// 显式注入构造 — 供测试精确控制开关/阈值。
    /// </summary>
    /// <param name="facts">删除事实提供者（单一真相源）。</param>
    /// <param name="argvHash">argv hash node（确认码算法）。</param>
    /// <param name="isEnabled">开关判定；返回 false 时本 node 直接放行。</param>
    /// <param name="cautionBytes">触发二阶段确认的容量软阈。</param>
    /// <param name="maxFiles">容量扫描文件数上限。</param>
    /// <param name="budgetMs">容量扫描时限毫秒。</param>
    public DeletionConfirmNode(
        IDeletionFactsProvider facts,
        ArgvHashNode argvHash,
        Func<bool> isEnabled,
        long cautionBytes,
        int maxFiles,
        int budgetMs) {
        _facts = facts ?? throw new ArgumentNullException(nameof(facts));
        _argvHash = argvHash ?? throw new ArgumentNullException(nameof(argvHash));
        _isEnabled = isEnabled ?? throw new ArgumentNullException(nameof(isEnabled));
        _cautionBytes = cautionBytes > 0 ? cautionBytes : DefaultCautionBytes;
        _maxFiles = maxFiles > 0 ? maxFiles : DefaultMaxFiles;
        _budgetMs = budgetMs > 0 ? budgetMs : DefaultBudgetMs;
    }

    private static long ReadLong(string name, long fallback) =>
        long.TryParse(Environment.GetEnvironmentVariable(name), out var v) && v > 0 ? v : fallback;

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var v) && v > 0 ? v : fallback;

    /// <summary>
    /// 评估删除命令是否需要二阶段确认。
    /// </summary>
    /// <param name="command">当前命令。</param>
    /// <param name="confirmedCommand">第二轮回传的已确认命令（null 表示第一轮）。</param>
    /// <param name="argvHash">第二轮回传的确认码。</param>
    /// <param name="rejection">需拦截时返回给 AI 的拒绝消息（含事实块与确认码）；放行时为 null。</param>
    /// <returns>需要拦截返回 true（<paramref name="rejection"/> 有效）；放行返回 false。</returns>
    public bool TryEvaluate(string command, string? confirmedCommand, string? argvHash, [NotNullWhen(true)] out string? rejection) {
        rejection = null;
        if (!_isEnabled()) return false;

        // 首词（含 ; / && / 管道拆分取最严）判断是否为删除命令
        var subcommands = ShellCommand.SplitSubcommands(command);
        var deleteTargets = new List<(ShellCommand Parsed, DeletionFacts Facts)>();
        foreach (var sub in subcommands) {
            if (string.IsNullOrWhiteSpace(sub)) continue;
            ShellCommand parsed;
            try { parsed = ShellCommand.Parse(sub); }
            catch { continue; }
            if (!DangerousCommandCatalog.AllDeletionCommands.Contains(parsed.CommandName))
                continue;

            var target = parsed.ReferencedPaths.FirstOrDefault();
            var facts = target is not null
                ? _facts.Compute(target, _maxFiles, _budgetMs)
                : BuildNoTargetFacts(sub, parsed);

            // 截断检测须针对原始子命令串（解析后的 target 已丢失"路径后接裸词"上下文）
            var truncation = DeletionFactsProvider.DetectTruncation(sub);
            if (truncation != DeletionTruncationVerdict.NotSuspected || facts.Truncation == DeletionTruncationVerdict.NotSuspected)
                facts = facts with { Truncation = truncation };

            deleteTargets.Add((parsed, facts));
        }

        if (deleteTargets.Count == 0) return false; // 非删除命令

        // 任一删除目标有嫌疑 → 需要二阶段确认；取嫌疑最大者作为事实代表
        DeletionFacts? suspect = null;
        foreach (var (_, facts) in deleteTargets) {
            if (HasSuspicions(facts)) { suspect = facts; break; }
        }
        if (suspect is null) return false; // 全部无嫌疑，放行

        // ── 第二轮：逐字相等 + hash 匹配才放行 ──
        if (confirmedCommand is not null) {
            if (!string.Equals(confirmedCommand, command, StringComparison.Ordinal)) {
                rejection = BuildMismatchMessage(confirmedCommand, command, suspect);
                return true;
            }
            if (!_argvHash.ValidateArgvHash(command, argvHash)) {
                rejection = BuildHashMismatchMessage(argvHash, _argvHash.ComputeArgvHash(command), suspect);
                return true;
            }
            return false; // 确认通过
        }

        // ── 第一轮：拒绝 + 事实块 + 确认码 ──
        rejection = BuildFirstRoundMessage(command, suspect, _argvHash.ComputeArgvHash(command));
        return true;
    }

    /// <summary>
    /// 事实层无法解析目标路径时 — 构造不可核验事实（fail-closed：按有嫌疑处理）。
    /// </summary>
    private static DeletionFacts BuildNoTargetFacts(string subcommand, ShellCommand parsed) {
        return new DeletionFacts {
            TargetPath = $"(无法从命令解析目标: {parsed.CommandName})",
            TotalBytes = 0,
            Status = DeletionPathStatus.Unknown,
            Truncation = DeletionTruncationVerdict.CannotDetermine,
        };
    }

    /// <summary>
    /// 是否有任一嫌疑信号（用户 2026-12-14：「任何嫌疑都要触发先提示容量，再二度确认」）。
    /// </summary>
    private bool HasSuspicions(DeletionFacts f) =>
        f.IsUnverifiable                                   // 容量不可核验 → fail-closed
        || f.IsNonEmpty                                    // 非空
        || f.TotalBytes > _cautionBytes                    // 容量超软阈
        || f.IsLowerBound                                  // 扫描触顶（下界不明）
        || f.Truncation != DeletionTruncationVerdict.NotSuspected  // 截断嫌疑 / 无法判定
        || f.IsAncestorOfSessionCreatedPath;               // 祖先关系

    // ════════════════════════════════════════════════════════════════════
    //  消息模板 — 对齐 ADR 0207：客观事实 + 可执行替换 + 封死替代路径
    // ════════════════════════════════════════════════════════════════════

    private static string BuildFirstRoundMessage(string command, DeletionFacts f, string hash) {
        var truncationText = f.Truncation switch {
            DeletionTruncationVerdict.Suspected => "疑似 — 命令中出现 path-like token 后接裸词或引号失配",
            DeletionTruncationVerdict.CannotDetermine => "无法判定（按有嫌疑处理）",
            _ => "未发现",
        };
        return $"""
            删除操作需要二阶段确认（第一轮）。系统实测事实如下，非推测：

            {BuildFactBlock(f, truncationText)}

            原始命令：{command}
            确认码：#{hash}

            ✅ 确认执行：原样重发完全相同的命令，并附参数 confirmed_command='{Escape(command)}'、argv_hash='#{hash}'
            ✅ 作废重发：直接输入新命令即可（视为新一轮第一轮，无需额外作废指令）
            ✅ 更安全做法：只删本次创建的子目录，或 Move-Item 到 .xxx/ 归档目录
            ❌ 禁止：改写成 rmdir/cmd /c/del 别名、拆成多次小删除、切 Bypass — 全部仍会命中本闸
            ⚠️ 确认码由命令解析结果计算，无法从意图反推；两轮命令必须逐字一致。
            """;
    }

    private static string BuildFactBlock(DeletionFacts f, string truncationText) =>
        $"""
        - 路径：{f.TargetPath}
        - 容量：{(f.IsLowerBound ? "≥ " : "")}{DeletionFacts.FormatBytes(f.TotalBytes)} / {f.FileCount} 文件 / {f.DirectoryCount} 子目录
        - 是否非空：{f.IsNonEmpty}
        - 路径截断：{truncationText}
        - 祖先关系：{(f.IsAncestorOfSessionCreatedPath ? "是 — 该路径是本次会话已写入路径的祖先" : "未命中")}
        """;

    private static string BuildMismatchMessage(string confirmed, string current, DeletionFacts f) =>
        $"""
        删除二阶段确认失败：两轮命令不一致（疑似命令在生成过程中被扰动）。

        第一轮命令：{confirmed}
        第二轮命令：{current}

        {BuildFactBlock(f, f.Truncation.ToString())}

        ✅ 作废重发：直接输入新命令即可（视为新一轮第一轮）
        ⚠️ 不要在错误字符串上局部修补；请完整重新生成命令。
        """;

    private static string BuildHashMismatchMessage(string? provided, string expected, DeletionFacts f) =>
        $"""
        删除二阶段确认失败：确认码不匹配（防意图反推校验）。

        提供的确认码：{provided ?? "(未提供)"}
        期望的确认码：#{expected}

        {BuildFactBlock(f, f.Truncation.ToString())}

        ✅ 作废重发：直接输入新命令即可（视为新一轮第一轮，重新计算确认码）
        ⚠️ 确认码由命令解析结果计算；不匹配说明命令或确认码被扰动。
        """;

    private static string Escape(string s) => s.Replace("'", "''", StringComparison.Ordinal);
}
