namespace Core.Security.Platform;

/// <summary>
/// 平台护栏基类 — 模板方法固定「保留设备名 → 设备符号 → 原始设备 → 关键文件 → 受保护路径 → 高危命令 → 平台特有钩子」
/// 的判定顺序，共享命令扫描、路径归一与规则匹配；各平台子类只提供数据规则与差异钩子（ADR 0239）。
/// </summary>
public abstract partial class PlatformGuardBase : IPlatformGuard {
    /// <summary>规则集（YAML 唯一来源）。</summary>
    protected PlatformGuardRules Rules { get; }

    /// <summary>构造基类护栏。</summary>
    /// <param name="rules">平台护栏规则集。</param>
    protected PlatformGuardBase(PlatformGuardRules rules) =>
        Rules = rules ?? throw new ArgumentNullException(nameof(rules));

    /// <inheritdoc />
    public abstract PlatformOs Kind { get; }

    /// <inheritdoc />
    public string DisplayName => Section.DisplayName;

    /// <summary>当前平台对应的规则段。</summary>
    protected PlatformGuardSection Section => Rules.For(Kind);

    /// <inheritdoc />
    public PlatformGuardFinding? Evaluate(PlatformGuardContext context) => EvaluateCore(context);

    /// <inheritdoc />
    public PlatformGuardFinding? EvaluatePath(string path) => EvaluatePathCore(path);

    private PlatformGuardFinding? EvaluateCore(PlatformGuardContext context) {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(context.Command)) return null;

        var scan = PlatformCommandScan.Create(context.Command);
        var probe = new GuardProbe(
            scan.Words,
            scan.RedirectTargets,
            scan.Subcommands,
            HasMutatingCommand(scan.Words),
            IsSinglePathEvaluation: false,
            context.WorkingDirectory ?? string.Empty,
            context.Command);
        return EvaluateProbe(probe);
    }

    private PlatformGuardFinding? EvaluatePathCore(string path) {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var trimmed = path.Trim();
        var scan = PlatformCommandScan.Create(trimmed);
        var words = scan.Words.Count > 0 ? scan.Words : new[] { trimmed };
        var redirects = new[] { new PlatformRedirectTarget(">", trimmed) };
        var probe = new GuardProbe(
            words,
            redirects,
            Array.Empty<string>(),
            HasMutatingCommand: true,
            IsSinglePathEvaluation: true,
            WorkingDirectory: string.Empty,
            RawText: trimmed);
        return EvaluateProbe(probe);
    }

    private PlatformGuardFinding? EvaluateProbe(GuardProbe probe) =>
        CheckReservedDevices(probe)
        ?? CheckDeniedSymbols(probe)
        ?? CheckRawDevices(probe)
        ?? CheckCriticalPaths(probe)
        ?? CheckProtectedPaths(probe)
        ?? CheckDangerousCommands(probe)
        ?? CheckPlatformSpecific(probe);

    /// <summary>检查重定向/写入目标是否命中保留设备名（Windows 覆写）。</summary>
    private PlatformGuardFinding? CheckReservedDevices(GuardProbe probe) {
        var targets = probe.IsSinglePathEvaluation
            ? probe.Words
            : probe.RedirectTargets.Select(static r => r.Target);
        foreach (var target in targets) {
            var device = FindReservedDeviceInPath(target);
            if (device is not null) {
                return CreateReservedDeviceFinding(device, target, probe.IsSinglePathEvaluation);
            }
        }
        return null;
    }

    /// <summary>检查设备命名空间前缀（\\.\、\\?\GLOBALROOT 等）— 任何访问都拒绝。</summary>
    private PlatformGuardFinding? CheckDeniedSymbols(GuardProbe probe) {
        if (Section.DeniedPathPrefixes.Count == 0) return null;

        foreach (var prefix in Section.DeniedPathPrefixes) {
            foreach (var candidate in EnumeratePathTokens(probe)) {
                var normalized = NormalizeSymbolText(candidate);
                if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                    return CreateDeniedSymbolFinding(prefix, candidate);
                }
            }
            var raw = NormalizeSymbolText(probe.RawText);
            if (ContainsPrefixAtBoundary(raw, prefix)) {
                return CreateDeniedSymbolFinding(prefix, prefix);
            }
        }
        return null;
    }

    /// <summary>检查原始设备节点正则（/dev/disk*、/dev/sd* 等）— 任何访问都拒绝。</summary>
    private PlatformGuardFinding? CheckRawDevices(GuardProbe probe) {
        if (Section.RawDevicePatterns.Count == 0) return null;

        foreach (var candidate in EnumeratePathCandidates(probe, includeRedirects: true)) {
            var normalized = NormalizePath(candidate, probe.WorkingDirectory);
            if (TryMatchAny(Section.RawDevicePatterns, candidate, out _) ||
                TryMatchAny(Section.RawDevicePatterns, normalized, out _)) {
                return CreateRawDeviceFinding(candidate);
            }
        }
        return null;
    }

    /// <summary>平台特有钩子 — 子类覆写（如 Windows 的 NTFS ADS / 尾部点空格 / 盘符相对路径）。</summary>
    /// <param name="probe">扫描探针。</param>
    /// <returns>命中结果；未命中返回 null。</returns>
    protected virtual PlatformGuardFinding? CheckPlatformSpecific(GuardProbe probe) => null;

    /// <summary>解析路径段里的保留设备名（Windows 子类用 <c>RetainedDeviceNames</c> 覆写）。</summary>
    /// <param name="segment">单个路径段。</param>
    /// <param name="deviceName">解析出的规范设备名（小写）。</param>
    /// <returns>是保留设备名返回 true。</returns>
    protected virtual bool TryResolveReservedDeviceName(string segment, [NotNullWhen(true)] out string? deviceName) {
        deviceName = null;
        return false;
    }

    private string? FindReservedDeviceInPath(string path) {
        if (string.IsNullOrWhiteSpace(path)) return null;
        foreach (var segment in path.Split('/', '\\')) {
            if (TryResolveReservedDeviceName(segment, out var device)) return device;
        }
        return null;
    }

    /// <summary>构造保留设备名拒绝结果 — Windows 子类覆写为历史文案（JCC9005）。</summary>
    /// <param name="device">规范设备名。</param>
    /// <param name="matched">命中目标原文。</param>
    /// <param name="isPathEvaluation">是否为结构化路径评估。</param>
    /// <returns>判定结果。</returns>
    protected virtual PlatformGuardFinding CreateReservedDeviceFinding(string device, string matched, bool isPathEvaluation)
        => CreateFinding(
            PlatformGuardCategory.ReservedDevice,
            "reserved-device",
            matched,
            $"检测到 {DisplayName} 保留设备名 '{device}' — 该名称指向系统设备而非普通文件。",
            ["改用普通文件名或 /dev/null"]);

    /// <summary>构造设备符号拒绝结果。</summary>
    /// <param name="prefix">命中的前缀。</param>
    /// <param name="matched">命中片段。</param>
    /// <returns>判定结果。</returns>
    protected PlatformGuardFinding CreateDeniedSymbolFinding(string prefix, string matched)
        => CreateFinding(
            PlatformGuardCategory.RawDevice,
            "device-namespace",
            matched,
            $"检测到 {DisplayName} 设备命名空间/原始设备路径 '{prefix}'（命中 '{matched}'）— 此类路径绕过常规文件系统路径语义，" +
            "可直接读写磁盘/内核设备或系统对象，误操作会导致数据不可逆损坏。\n\n" +
            "✅ 推荐做法：只操作工作区内的普通文件路径；确需访问设备/磁盘请由用户手动执行并确认。\n" +
            "❌ 禁止尝试：改用其他设备命名空间前缀绕过 —— 全部会被拦截。",
            ["只操作工作区内的普通文件路径", "设备/磁盘操作交由用户手动执行"]);

    /// <summary>构造原始设备节点拒绝结果。</summary>
    /// <param name="matched">命中路径。</param>
    /// <returns>判定结果。</returns>
    protected PlatformGuardFinding CreateRawDeviceFinding(string matched)
        => CreateFinding(
            PlatformGuardCategory.RawDevice,
            "raw-device",
            matched,
            $"检测到 {DisplayName} 原始设备节点 '{matched}' — 直接访问块设备/裸内存会绕过文件系统保护，" +
            "读会泄露原始磁盘数据，写会破坏分区表、文件系统或内核内存。\n\n" +
            "✅ 推荐做法：只操作工作区内的普通文件；磁盘/分区操作请交由用户手动执行并确认。\n" +
            "❌ 禁止尝试：改用 /dev/zero、/dev/random 或重定向到块设备绕过 —— 全部会被拦截。",
            ["只操作工作区内的普通文件", "磁盘/分区操作交由用户手动执行"]);

    /// <summary>统一构造判定结果。</summary>
    /// <param name="category">类别。</param>
    /// <param name="ruleId">规则 id。</param>
    /// <param name="matched">命中片段。</param>
    /// <param name="message">完整消息。</param>
    /// <param name="suggestions">建议列表。</param>
    /// <returns>判定结果。</returns>
    protected PlatformGuardFinding CreateFinding(
        PlatformGuardCategory category, string ruleId, string matched, string message, IReadOnlyList<string> suggestions)
        => new(Kind, ruleId, category, matched, message, suggestions);

    /// <summary>平台路径比较口径 — Linux 大小写敏感；Windows/macOS 默认大小写不敏感。</summary>
    protected virtual StringComparison PathComparison =>
        Kind == PlatformOs.Linux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>符号文本归一钩子 — Windows 把正斜杠统一为反斜杠后再匹配设备前缀。</summary>
    /// <param name="text">原始文本。</param>
    /// <returns>归一后的匹配文本。</returns>
    protected virtual string NormalizeSymbolText(string text) => text;

    /// <summary>内部扫描探针 — 把 scan 结果与派生标记打包给各检查步骤。</summary>
    /// <param name="Words">词列表。</param>
    /// <param name="RedirectTargets">重定向目标。</param>
    /// <param name="Subcommands">子命令文本。</param>
    /// <param name="HasMutatingCommand">是否含变更类命令。</param>
    /// <param name="IsSinglePathEvaluation">是否单路径评估。</param>
    /// <param name="WorkingDirectory">工作目录。</param>
    /// <param name="RawText">原始文本。</param>
    protected sealed record GuardProbe(
        IReadOnlyList<string> Words,
        IReadOnlyList<PlatformRedirectTarget> RedirectTargets,
        IReadOnlyList<string> Subcommands,
        bool HasMutatingCommand,
        bool IsSinglePathEvaluation,
        string WorkingDirectory,
        string RawText);
}
