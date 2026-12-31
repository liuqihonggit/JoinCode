namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 删除确认 node — 任何删除命令只要带有嫌疑信号（非空 / 容量超阈 / 递归强制 /
/// 路径截断 / 祖先关系 / 容量不可核验），先回显<see cref="DeletionFacts"/>客观事实 +
/// 确认码；hash 只防参数漂移，最终必须由人类 Ask 授权（TASK265 / ADR 0214）。
/// <para>
/// 与 ADR 0171 单次执行票据的区别：本 node 在 Bash 防御链内，不受票据短路；第二轮必须重新过链。
/// 与 ADR 0113 argv-hash node 的关系：复用 <see cref="ArgvHashNode"/> 的 hash 算法（防意图反推），
/// 但触发条件从「MTP 扰动开关」改为「删除嫌疑」，二者串联互不替代。
/// </para>
/// </summary>
public sealed class DeletionConfirmNode {
    private readonly IDeletionFactsProvider _facts;
    private readonly ArgvHashNode _argvHash;
    private readonly long _cautionBytes;
    private readonly int _maxFiles;
    private readonly int _budgetMs;
    private readonly long _warnBytes;
    private readonly int _maxDeleteFiles;
    private readonly Func<bool> _isEnabled;
    private readonly DeletionGateChain _gateChain;

    /// <summary>删除确认专用确认模式（审计区分用）。</summary>
    public const string ConfirmReason = "DeletionConfirm";

    /// <summary>默认容量软阈：1 MiB（超过即算容量嫌疑）。</summary>
    private static readonly long DefaultCautionBytes = FeatureFlagCatalog.GetLong("DeletionConfirmNode.DefaultCautionBytes"); // yaml默认 1024 * 1024

    /// <summary>默认容量硬阈：512 MiB（0.5GB，达到即阻断）。</summary>
    private static readonly long DefaultWarnBytes = FeatureFlagCatalog.GetLong("DeletionConfirmNode.DefaultWarnBytes"); // yaml默认 512L * 1024 * 1024

    private static readonly int DefaultMaxFiles = FeatureFlagCatalog.GetInt("DeletionConfirmNode.DefaultMaxFiles"); // yaml默认 200_000
    private static readonly int DefaultBudgetMs = FeatureFlagCatalog.GetInt("DeletionConfirmNode.DefaultBudgetMs"); // yaml默认 1500
    private static readonly int DefaultMaxDeleteFiles = FeatureFlagCatalog.GetInt("DeletionConfirmNode.DefaultMaxDeleteFiles"); // yaml默认 1000

    /// <summary>
    /// DI 友好构造 — 开关与阈值统一从 <see cref="JccFeatureFlags"/> / <see cref="FeatureFlagCatalog"/> 读取（AGENTS §3.2-10）。
    /// </summary>
    /// <param name="facts">删除事实提供者（单一真相源）。</param>
    /// <param name="argvHash">argv hash node（确认码算法）。</param>
    /// <param name="gateChain">删除闸门策略链（DI 注入 YAML 零件；null 用默认链，测试/旧装配兼容）。</param>
    public DeletionConfirmNode(IDeletionFactsProvider facts, ArgvHashNode argvHash, DeletionGateChain? gateChain = null)
        : this(facts, argvHash, static () => JccFeatureFlags.DeletionConfirmEnabled,
               FeatureFlagCatalog.GetLong("DeletionCautionBytes"),
               FeatureFlagCatalog.GetInt("DeletionScanMaxFiles"),
               FeatureFlagCatalog.GetInt("DeletionScanBudgetMs"),
               FeatureFlagCatalog.GetLong("DeletionWarnBytes"),
               FeatureFlagCatalog.GetInt("DeletionMaxFiles"),
               gateChain) {
    }

    /// <summary>
    /// 显式注入构造 — 供测试精确控制开关/阈值（保留原 6 参签名，硬阈使用默认值）。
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
        int budgetMs)
        : this(facts, argvHash, isEnabled, cautionBytes, maxFiles, budgetMs,
               DefaultWarnBytes, DefaultMaxDeleteFiles) {
    }

    /// <summary>
    /// 显式注入构造（完整版） — 供测试同时控制硬闸阈值。
    /// </summary>
    /// <param name="facts">删除事实提供者（单一真相源）。</param>
    /// <param name="argvHash">argv hash node（确认码算法）。</param>
    /// <param name="isEnabled">开关判定；返回 false 时本 node 直接放行。</param>
    /// <param name="cautionBytes">触发二阶段确认的容量软阈。</param>
    /// <param name="maxFiles">容量扫描文件数上限。</param>
    /// <param name="budgetMs">容量扫描时限毫秒。</param>
    /// <param name="warnBytes">容量硬阈（达到即阻断）。</param>
    /// <param name="maxDeleteFiles">文件数硬阈（超过即阻断）。</param>
    /// <param name="gateChain">删除闸门策略链；null 用默认链。</param>
    public DeletionConfirmNode(
        IDeletionFactsProvider facts,
        ArgvHashNode argvHash,
        Func<bool> isEnabled,
        long cautionBytes,
        int maxFiles,
        int budgetMs,
        long warnBytes,
        int maxDeleteFiles,
        DeletionGateChain? gateChain = null) {
        _facts = facts ?? throw new ArgumentNullException(nameof(facts));
        _argvHash = argvHash ?? throw new ArgumentNullException(nameof(argvHash));
        _isEnabled = isEnabled;
        _cautionBytes = cautionBytes > 0 ? cautionBytes : DefaultCautionBytes;
        _maxFiles = maxFiles > 0 ? maxFiles : DefaultMaxFiles;
        _budgetMs = budgetMs > 0 ? budgetMs : DefaultBudgetMs;
        _warnBytes = warnBytes > 0 ? warnBytes : DefaultWarnBytes;
        _maxDeleteFiles = maxDeleteFiles > 0 ? maxDeleteFiles : DefaultMaxDeleteFiles;
        _gateChain = gateChain ?? DeletionGateChain.Default;
    }

    /// <summary>
    /// 判断命令中是否包含删除动作（含管道右侧、<c>;</c> / <c>&amp;&amp;</c> 子命令）。
    /// <para>与 <see cref="TryEvaluate"/> 共用同一识别口径；外层分类中间件用它限定退让范围。</para>
    /// </summary>
    /// <param name="command">原始命令字符串。</param>
    /// <returns>包含删除命令返回 true。</returns>
    public static bool IsDeletionCommand(string command) {
        if (string.IsNullOrWhiteSpace(command)) return false;

        foreach (var stage in ShellCommand.SplitPipelineStages(command)) {
            if (string.IsNullOrWhiteSpace(stage)) continue;
            try {
                if (IsDeletionCommand(ShellCommand.Parse(stage))) return true;
            } catch {
                // 无法解析时不在识别层扩大范围；TryEvaluate 同样跳过该段，后续防御步骤仍按 fail-closed 处理。
                continue;
            }
        }
        return false;
    }

    private static bool IsDeletionCommand(ShellCommand parsed) =>
        DangerousCommandCatalog.AllDeletionCommands.Contains(parsed.CommandName);

    /// <summary>
    /// 评估删除命令是否需要二阶段确认。
    /// </summary>
    /// <param name="command">当前命令。</param>
    /// <param name="workingDirectory">命令的工作目录（用于解析相对路径；null 用进程当前目录）。</param>
    /// <param name="confirmedCommand">第二轮回传的已确认命令（null 表示第一轮）。</param>
    /// <param name="argvHash">第二轮回传的确认码（null/空码表示未提供）。</param>
    /// <param name="rejection">需拦截时返回给 AI 的拒绝消息（含事实块与确认码）；放行时为 null。</param>
    /// <returns>需要拦截返回 true（<paramref name="rejection"/> 有效）；放行返回 false。</returns>
    public bool TryEvaluate(
        string command,
        string? workingDirectory,
        string? confirmedCommand,
        ArgvHash? argvHash,
        [NotNullWhen(true)] out string? rejection) {
        rejection = null;
        // 硬闸（容量/文件数/ReparsePoint/不完整）必须先评估；人类授权也不能绕过硬闸。
        var (suspects, hardGateRejection) = CollectSuspects(command, workingDirectory);
        if (hardGateRejection is not null) {
            rejection = hardGateRejection;
            return true;
        }

        if (suspects.Count == 0) return false; // 非删除命令，或全部无嫌疑/空目标
        if (PermissionApprovalScope.Source == PermissionGrantSource.Human) return false; // 人类 Ask 已批准，且硬闸已通过
        var suspect = SelectRepresentative(suspects);

        // 开关关闭只降级“首次 hash 提示”这条额外文案；Ask 授权与硬闸永远保留。
        if (!_isEnabled()) {
            rejection = BuildApprovalRequiredMessage(command, suspect);
            return true;
        }

        // ── 第二轮：逐字相等 + hash 匹配只防参数漂移；仍必须有 Ask 授权 ──
        if (confirmedCommand is not null) {
            if (!string.Equals(confirmedCommand, command, StringComparison.Ordinal)) {
                rejection = BuildMismatchMessage(confirmedCommand, command, suspect);
                return true;
            }
            if (!_argvHash.ValidateArgvHash(command, argvHash)) {
                rejection = BuildHashMismatchMessage(argvHash, _argvHash.ComputeArgvHash(command), suspect);
                return true;
            }
            rejection = BuildApprovalRequiredMessage(command, suspect);
            return true;
        }

        // ── 第一轮：拒绝 + 事实块；AI 不得自证 ──
        rejection = BuildFirstRoundMessage(command, suspect, _argvHash.ComputeArgvHash(command));
        return true;
    }

    private (List<DeletionFacts> Suspects, string? Rejection) CollectSuspects(string command, string? workingDirectory) {
        // 按「最小执行单元」拆段（含管道右侧）：Get-ChildItem | Remove-Item 也必须能命中。
        var suspects = new List<DeletionFacts>();
        foreach (var sub in ShellCommand.SplitPipelineStages(command)) {
            if (string.IsNullOrWhiteSpace(sub)) continue;
            ShellCommand parsed;
            try { parsed = ShellCommand.Parse(sub); }
            catch { continue; }

            var candidates = new List<string>();
            if (IsDeletionCommand(parsed)) {
                candidates.Add(sub);
            } else {
                // 间接删除：bash -c / xargs rm / find -exec rm 等，展开内层命令后按同一套事实闸评估。
                foreach (var expanded in ExpandIndirectDeletion(parsed)) {
                    candidates.Add(expanded);
                }
            }

            foreach (var candidate in candidates) {
                ShellCommand candidateParsed;
                try { candidateParsed = ShellCommand.Parse(candidate); }
                catch { continue; }
                if (!IsDeletionCommand(candidateParsed)) continue;

                var facts = ComputeFacts(candidateParsed, candidate, workingDirectory);
                var gate = _gateChain.Evaluate(new DeletionGateContext {
                    Facts = facts,
                    WarnBytes = _warnBytes,
                    MaxFiles = _maxDeleteFiles,
                    CautionBytes = _cautionBytes,
                    ProtectSystemPaths = FeatureFlagCatalog.GetBool(JccFeatureFlag.DeletionProtectSystemPaths),
                    Rules = DeletionGuardRules.Default,
                });
                if (gate.Verdict == DeletionGateVerdict.Block) {
                    return (suspects, BuildHardGateMessage(command, facts, gate.Reason));
                }
                if (gate.Verdict == DeletionGateVerdict.RequireConfirm) {
                    suspects.Add(facts);
                }
            }
        }
        return (suspects, null);
    }

    /// <summary>计算一条删除子命令的全部目标事实 — 多目标逐个统计后合并，避免只看第一个而漏掉后面的非空目录。</summary>
    private DeletionFacts ComputeFacts(ShellCommand parsed, string subcommand, string? workingDirectory) {
        var truncation = DeletionFactsProvider.DetectTruncation(subcommand);
        var targets = ExtractDeleteTargets(parsed);
        if (targets.Count == 0)
            return BuildNoTargetFacts(parsed, truncation);

        var facts = new List<DeletionFacts>(targets.Count);
        foreach (var target in targets) {
            if (target.IndexOf('*') >= 0 || target.IndexOf('?') >= 0) {
                facts.Add(new DeletionFacts {
                    TargetPath = target,
                    Status = DeletionPathStatus.Unknown,
                    Truncation = truncation,
                });
                continue;
            }

            var resolved = ResolveTargetPath(target, workingDirectory);
            facts.Add(_facts.Compute(resolved, _maxFiles, _budgetMs) with { Truncation = truncation });
        }

        return CombineFacts(facts, truncation);
    }

    /// <summary>
    /// 提取删除目标 — 从 <see cref="ShellCommand.ReferencedPaths"/> 出发并剔除开关式 token。
    /// <para>
    /// 不能直接用 <c>ReferencedPaths.FirstOrDefault()</c>：<c>del /f /s /q C:\dir</c> 的
    /// <c>/f</c> / <c>/s</c> / <c>/q</c> 会被 <see cref="ShellCommand"/> 识别成 Unix 路径，
    /// 只看第一个等于不检查真正的 <c>C:\dir</c>。
    /// </para>
    /// </summary>
    internal static IReadOnlyList<string> ExtractDeleteTargets(ShellCommand parsed) {
        var result = new List<string>();
        foreach (var path in parsed.ReferencedPaths) {
            var token = path.Trim().Trim('"', '\'').TrimEnd(',');
            if (token.Length == 0) continue;
            if (IsFlagToken(parsed.CommandName, token)) continue;
            result.Add(token);
        }
        return result;
    }

    private static bool IsFlagToken(string commandName, string token) {
        if (token[0] == '-') return true; // -Recurse / -rf 等（ReferencedPaths 通常已排除，这里再兜底）
        if (token[0] != '/') return false;

        // cmd 删除命令的 /s /q /f /a /p、/a:r 等单字母开关；Unix 绝对路径（/tmp/foo）保留。
        if (!IsCmdDeletionCommand(commandName)) return false;
        return token.Length <= 3 || token.Contains(':');
    }

    private static bool IsCmdDeletionCommand(string commandName) =>
        commandName.Equals("del", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("erase", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("rmdir", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("rd", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 展开间接删除命令 — <c>bash -c "rm ..."</c>、<c>xargs rm ...</c>、<c>find ... -exec rm ...</c>、
    /// <c>cmd /c ...</c>、<c>powershell -Command ...</c> 的内层命令（FIX010 遗留）。
    /// <para>只做一层展开；无法证明内层的（编码命令/变量拼接）继续由上游守卫/CmdIndirectCallGuard 处理。</para>
    /// </summary>
    internal static IReadOnlyList<string> ExpandIndirectDeletion(ShellCommand parsed) {
        var name = parsed.CommandName;
        if (IsShellLauncher(name)) {
            var index = IndexOfFlag(parsed.Arguments, "-c");
            return index >= 0 && index + 1 < parsed.Arguments.Count
                ? [parsed.Arguments[index + 1]]
                : [];
        }

        if (name.Equals("xargs", StringComparison.OrdinalIgnoreCase)) {
            var index = IndexOfDeletionCommand(parsed.Arguments);
            return index >= 0 ? [string.Join(' ', parsed.Arguments.Skip(index))] : [];
        }

        if (name.Equals("find", StringComparison.OrdinalIgnoreCase)) {
            var index = IndexOfFlag(parsed.Arguments, "-exec", "-execdir");
            return index >= 0 ? [ExtractFindExec(parsed.Arguments, index + 1)] : [];
        }

        if (name.Equals("cmd", StringComparison.OrdinalIgnoreCase)
            || name.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)) {
            var index = IndexOfFlag(parsed.Arguments, "/c", "/k");
            return index >= 0 && index + 1 < parsed.Arguments.Count
                ? [string.Join(' ', parsed.Arguments.Skip(index + 1))]
                : [];
        }

        if (name.Equals("powershell", StringComparison.OrdinalIgnoreCase)
            || name.Equals("pwsh", StringComparison.OrdinalIgnoreCase)) {
            var index = IndexOfFlag(parsed.Arguments, "-command", "-c");
            return index >= 0 && index + 1 < parsed.Arguments.Count
                ? [string.Join(' ', parsed.Arguments.Skip(index + 1))]
                : [];
        }

        return [];
    }

    private static bool IsShellLauncher(string commandName) =>
        commandName.Equals("bash", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("sh", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("zsh", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("dash", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("ksh", StringComparison.OrdinalIgnoreCase)
        || commandName.Equals("fish", StringComparison.OrdinalIgnoreCase);

    private static int IndexOfFlag(IReadOnlyList<string> arguments, params string[] flags) {
        for (var i = 0; i < arguments.Count; i++) {
            var token = arguments[i];
            foreach (var flag in flags) {
                if (token.Equals(flag, StringComparison.OrdinalIgnoreCase)) return i;
            }
        }
        return -1;
    }

    private static int IndexOfDeletionCommand(IReadOnlyList<string> arguments) {
        for (var i = 0; i < arguments.Count; i++) {
            if (IsDeletionCommandName(arguments[i])) return i;
        }
        return -1;
    }

    private static bool IsDeletionCommandName(string token) =>
        DangerousCommandCatalog.AllDeletionCommands.Contains(token.Trim('"', '\''));

    private static string ExtractFindExec(IReadOnlyList<string> arguments, int start) {
        var parts = new List<string>();
        for (var i = start; i < arguments.Count; i++) {
            var token = arguments[i];
            if (token is ";" or "\\;" or "+") break;
            parts.Add(token);
        }
        return string.Join(' ', parts);
    }

    /// <summary>相对路径按命令的工作目录解析成绝对路径 — 不能依赖进程 cwd（工作目录可由工具参数指定）。</summary>
    internal static string ResolveTargetPath(string target, string? workingDirectory) {
        var trimmed = target.Trim();
        var normalized = PathNormalizer.Normalize(trimmed);
        if (normalized.Length == 0) return trimmed; // "/" / "\" 等根路径被 PathNormalizer 去尾后为空，原样保留
        if (Path.IsPathRooted(normalized)) {
            // "C:\" 会被归一化成 "C:"，补回分隔符避免 DirectoryExists 落到盘符当前目录。
            if (normalized.Length == 2 && normalized[1] == ':'
                && (trimmed.EndsWith('\\') || trimmed.EndsWith('/')))
                return normalized + Path.DirectorySeparatorChar;
            return normalized;
        }

        var baseDirectory = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : workingDirectory;
        try {
            return Path.GetFullPath(Path.Combine(baseDirectory, normalized));
        } catch {
            return Path.Combine(baseDirectory, normalized);
        }
    }

    /// <summary>合并多个目标的事实 — 容量/数量求和；任一目标不可核验时整体按 fail-closed 保留。</summary>
    private static DeletionFacts CombineFacts(
        IReadOnlyList<DeletionFacts> facts,
        DeletionTruncationVerdict truncation) {
        if (facts.Count == 1) return facts[0];

        var status = facts.Any(static f => f.Status == DeletionPathStatus.AccessDenied)
            ? DeletionPathStatus.AccessDenied
            : facts.Any(static f => f.Status == DeletionPathStatus.Unknown)
                ? DeletionPathStatus.Unknown
                : facts.Any(static f => f.Status == DeletionPathStatus.Found)
                    ? DeletionPathStatus.Found
                    : DeletionPathStatus.NotFound;

        return new DeletionFacts {
            TargetPath = string.Join(
                " | ",
                facts.Select(static f => f.TargetPath).Distinct(StringComparer.OrdinalIgnoreCase)),
            TotalBytes = facts.Sum(static f => f.TotalBytes),
            FileCount = facts.Sum(static f => f.FileCount),
            DirectoryCount = facts.Sum(static f => f.DirectoryCount),
            ReparsePointCount = facts.Sum(static f => f.ReparsePointCount),
            IsTargetReparsePoint = facts.Any(static f => f.IsTargetReparsePoint),
            IsIncomplete = facts.Any(static f => f.IsIncomplete),
            MaxFileBytes = facts.Max(static f => f.MaxFileBytes),
            IsLowerBound = facts.Any(static f => f.IsLowerBound),
            IsBuildArtifact = facts.All(static f => f.IsBuildArtifact),
            Fingerprint = CombineFingerprint(facts),
            Status = status,
            Truncation = truncation,
        };
    }

    /// <summary>合并多个目标的指纹 — 任一目标没有指纹时返回 null，避免产生不可核验的合成指纹。</summary>
    private static string? CombineFingerprint(IReadOnlyList<DeletionFacts> facts) {
        var fingerprints = new List<string>(facts.Count);
        foreach (var fact in facts) {
            if (string.IsNullOrWhiteSpace(fact.Fingerprint)) return null;
            fingerprints.Add(fact.Fingerprint);
        }
        var payload = string.Join("\n", fingerprints);
        return "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    /// <summary>事实层无法解析目标路径时 — 构造不可核验事实（fail-closed：按有嫌疑处理）。</summary>
    private static DeletionFacts BuildNoTargetFacts(ShellCommand parsed, DeletionTruncationVerdict truncation) {
        return new DeletionFacts {
            TargetPath = $"(无法从命令解析目标: {parsed.CommandName})",
            TotalBytes = 0,
            Status = DeletionPathStatus.Unknown,
            Truncation = truncation,
        };
    }

    /// <summary>
    /// 选取代表性嫌疑事实 — 不可核验 / 下界 / 截断优先，其次容量最大。
    /// </summary>
    private static DeletionFacts SelectRepresentative(IReadOnlyList<DeletionFacts> suspects) {
        var best = suspects[0];
        foreach (var candidate in suspects.Skip(1)) {
            var candidateRank = SuspectRank(candidate);
            var bestRank = SuspectRank(best);
            if (candidateRank > bestRank || (candidateRank == bestRank && candidate.TotalBytes > best.TotalBytes))
                best = candidate;
        }
        return best;
    }

    private static int SuspectRank(DeletionFacts facts) {
        if (facts.IsUnverifiable) return 3;
        if (facts.IsLowerBound) return 2;
        return facts.Truncation != DeletionTruncationVerdict.NotSuspected ? 1 : 0;
    }

    /// <summary>
    /// 构建硬闸阻断消息 — 0.5GB/1000 文件/ReparsePoint/枚举不完整等不可由 AI 自行确认的场景。
    /// </summary>
    private static string BuildHardGateMessage(string command, DeletionFacts f, string reason) =>
        $"""
        ⛔ 删除被硬闸阻断：{reason}

        {BuildFactBlock(f)}

        原始命令：{command}

        ✅ 正确做法：停止本轮，把以上解析后事实原样报告给用户；普通路径/命令表述问题可先 dry_run，再改用 delete_path 默认软删除（可恢复）；已超硬阈的目标由用户手动执行。
        ❌ 禁止：拆成多次小删除、换用 rmdir/cmd /c/del 别名、切换 Bypass、改用脚本/解释器绕过。
        ⚠️ 本级别必须人工介入，AI 不得代为确认。
        """;

    // ════════════════════════════════════════════════════════════════════
    //  消息模板 — 对齐 ADR 0207：客观事实 + 可执行替换 + 封死替代路径
    // ════════════════════════════════════════════════════════════════════

    private static string BuildFirstRoundMessage(string command, DeletionFacts f, ArgvHash hash) {
        var retentionDays = FeatureFlagCatalog.GetInt("DeletionTrashRetentionDays");
        return $"""
            删除操作需要人类授权（第一轮）— 命令未执行，目标仍在。系统实测事实如下，非推测：

            {BuildFactBlock(f)}

            原始命令：{command}
            确认码：#{hash.Value}（仅用于防参数漂移，不是批准凭证）

            ✅ 正确执行：让用户在 Ask 权限确认中批准后重试；AI 不得自证
            ✅ 参数核对：原样重发并附 confirmed_command 与 argv_hash 只用于防漂移，不能替代 Ask
            ✅ 更安全做法：改用 delete_path（默认移入 .jcc/trash，保留 {retentionDays} 天，可恢复）
            ❌ 禁止：改写成 rmdir/cmd /c/del 别名、拆成多次小删除、切 Bypass — 其他防护层仍会审查
            ⚠️ 确认码由命令解析结果计算；没有人类 Ask，即使 hash 正确也不会执行。
            """;
    }

    /// <summary>Ask 统一闸门 — 第二轮 hash 正确但无人类授权时拒绝。</summary>
    private static string BuildApprovalRequiredMessage(string command, DeletionFacts f) {
        var retentionDays = FeatureFlagCatalog.GetInt("DeletionTrashRetentionDays");
        return $"""
        ⛔ 删除需要人类授权（当前未获批准）

        {BuildFactBlock(f)}

        原始命令：{command}

        - 下一步：让用户在 Ask 权限确认中批准后重试；AI 不得自证。
        - 或改用 delete_path（默认移入 .jcc/trash，保留 {retentionDays} 天，可恢复）。
        """;
    }

    private static string BuildFactBlock(DeletionFacts f) =>
        $"""
        - 路径：{f.TargetPath}
        - 状态：{StatusText(f.Status)}
        - 容量：{(f.IsLowerBound ? "≥ " : "")}{DeletionFacts.FormatBytes(f.TotalBytes)}
          / {f.FileCount} 文件 / {f.DirectoryCount} 子目录
        - 最大单文件：{DeletionFacts.FormatBytes(f.MaxFileBytes)}
        - 链接命中：{f.ReparsePointCount}（目标本身={f.IsTargetReparsePoint}）
        - 枚举完整性：{CompletenessText(f)}
        - 清单指纹：{f.Fingerprint ?? "(不可用)"}
        - 是否非空：{(f.IsNonEmpty ? "是" : "否")}
        - 路径截断：{TruncationText(f.Truncation)}
        - 祖先关系：{(f.IsAncestorOfSessionCreatedPath ? "是 — 该路径是本次会话已写入路径的祖先" : "未命中")}
        """;

    private static string CompletenessText(DeletionFacts facts) {
        if (facts.IsIncomplete) return "不完整（权限/IO 异常，禁止删除）";
        return facts.IsLowerBound ? "预算耗尽（容量为下界）" : "完整";
    }

    private static string BuildMismatchMessage(string confirmed, string current, DeletionFacts f) =>
        $"""
        删除二阶段确认失败：两轮命令不一致（疑似命令在生成过程中被扰动）。

        第一轮命令：{confirmed}
        第二轮命令：{current}

        {BuildFactBlock(f)}

        ✅ 作废重发：直接输入新命令即可（视为新一轮第一轮）
        ⚠️ 不要在错误字符串上局部修补；请完整重新生成命令。
        """;

    private static string BuildHashMismatchMessage(ArgvHash? provided, ArgvHash expected, DeletionFacts f) =>
        $"""
        删除二阶段确认失败：确认码不匹配（防意图反推校验）。

        提供的确认码：{provided?.Value ?? "(未提供)"}
        期望的确认码：#{expected.Value}

        {BuildFactBlock(f)}

        ✅ 作废重发：直接输入新命令即可（视为新一轮第一轮，重新计算确认码）
        ⚠️ 确认码由命令解析结果计算；不匹配说明命令或确认码被扰动。
        """;

    private static string StatusText(DeletionPathStatus status) => status switch {
        DeletionPathStatus.NotFound => "目标不存在",
        DeletionPathStatus.AccessDenied => "访问被拒绝（容量不可核验，按超大删除处理）",
        DeletionPathStatus.Unknown => "无法核验（按有嫌疑处理）",
        _ => "存在",
    };

    private static string TruncationText(DeletionTruncationVerdict verdict) => verdict switch {
        DeletionTruncationVerdict.Suspected => "疑似 — 命令中出现 path-like token 后接裸词或引号失配",
        DeletionTruncationVerdict.CannotDetermine => "无法判定（按有嫌疑处理）",
        _ => "未发现",
    };
}
