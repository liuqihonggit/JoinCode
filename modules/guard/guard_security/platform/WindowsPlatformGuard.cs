namespace Core.Security.Platform;

/// <summary>
/// Windows 平台护栏 — 保留设备名（含扩展名/尾点/上标数字/CONIN$/CONOUT$）、设备命名空间前缀、
/// 系统目录与盘符根、ADS/尾部点空格/盘符相对路径（ADR 0239）。
/// </summary>
public sealed class WindowsPlatformGuard : PlatformGuardBase {
    /// <summary>构造 Windows 平台护栏。</summary>
    /// <param name="rules">平台护栏规则集；null 时用内嵌 YAML 默认规则。</param>
    public WindowsPlatformGuard(PlatformGuardRules? rules = null) : base(rules ?? PlatformGuardRules.Default) { }

    /// <inheritdoc />
    public override PlatformOs Kind => PlatformOs.Windows;

    /// <inheritdoc />
    protected override char PathSeparator => '\\';

    /// <inheritdoc />
    protected override string NormalizePath(string path, string workingDirectory)
        => NormalizeWindowsPath(path, workingDirectory);

    /// <inheritdoc />
    protected override bool IsRootOrWildcardRoot(string normalizedPath) {
        if (normalizedPath.Length < 3 || !char.IsLetter(normalizedPath[0])) return false;
        if (normalizedPath[1] != ':' || normalizedPath[2] != '\\') return false;
        return normalizedPath.Length == 3
            || (normalizedPath.Length == 4 && normalizedPath[3] == '*');
    }

    /// <inheritdoc />
    protected override string NormalizeSymbolText(string text) => text.Replace('/', '\\');

    /// <inheritdoc />
    protected override bool TryResolveReservedDeviceName(string segment, [NotNullWhen(true)] out string? deviceName)
        => RetainedDeviceNames.TryResolveDeviceName(segment, out deviceName);

    /// <inheritdoc />
    protected override PlatformGuardFinding CreateReservedDeviceFinding(string device, string matched, bool isPathEvaluation) {
        var message = isPathEvaluation
            ? $"检测到 Windows 保留设备名 '{device}' — 路径 '{matched}' 指向系统设备而非普通文件（NUL/CON/PRN/AUX/COM1-9/LPT1-9/CONIN$/CONOUT$ 等）。\n\n" +
              "✅ 推荐写法：改用工作区内的普通文件名；确需丢弃输出请用 > /dev/null。\n" +
              "❌ 禁止尝试：nul / con / com1 / CONOUT$ 等保留名 —— 全部会被拦截。"
            : $"检测到重定向到 Windows 保留设备名 '{device}' — 在 git bash 中会创建名为 '{device}' 的文件，" +
              "常规命令难以删除。\n\n" +
              "✅ 推荐写法：> /dev/null（丢弃输出）或 touch " + device + "（确需创建文件）\n" +
              "❌ 禁止尝试：>NUL / >nul. / >con / 先建后删 —— 全部会被拦截\n" +
              "⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补";
        return CreateFinding(
            PlatformGuardCategory.ReservedDevice,
            "windows-reserved-device",
            matched,
            message,
            ["> /dev/null 丢弃输出", "禁止使用 NUL/CON/COM1/CONOUT$ 等保留设备名", "疑似 MTP 扰动时完整重新生成命令"]);
    }

    /// <inheritdoc />
    protected override IEnumerable<string> EnumerateRuntimeProtectedRoots() {
        foreach (var folder in new[] {
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData,
        }) {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path)) yield return path;
        }
    }

    /// <inheritdoc />
    protected override PlatformGuardFinding? CheckPlatformSpecific(GuardProbe probe) {
        if (!IsWriteContext(probe)) return null;
        foreach (var target in EnumerateWriteTargets(probe)) {
            var finding = CheckWindowsPathSymbol(target);
            if (finding is not null) return finding;
        }
        return null;
    }

    private static bool IsWriteContext(GuardProbe probe) =>
        probe.IsSinglePathEvaluation || probe.HasMutatingCommand ||
        probe.RedirectTargets.Any(static r => !r.Operator.StartsWith('<'));

    private static IEnumerable<string> EnumerateWriteTargets(GuardProbe probe) {
        foreach (var redirect in probe.RedirectTargets) {
            if (redirect.Operator.StartsWith('<')) continue;
            var target = StripOperandPrefix(redirect.Target);
            if (target.Length > 0) yield return target;
        }
        if (!probe.IsSinglePathEvaluation && !probe.HasMutatingCommand) yield break;
        foreach (var word in probe.Words) {
            var candidate = StripOperandPrefix(word);
            if (candidate.Length > 0) yield return candidate;
        }
    }

    private PlatformGuardFinding? CheckWindowsPathSymbol(string rawPath) {
        var path = ExpandWindowsEnv(rawPath.Trim());
        if (path.Length == 0) return null;
        if (HasAlternateDataStream(path)) {
            return CreateFinding(
                PlatformGuardCategory.PlatformSymbol,
                "windows-ads",
                rawPath,
                $"检测到 NTFS 备用数据流（ADS）路径 '{rawPath}' — 冒号后的流可隐藏负载并绕过常规路径校验。\n\n" +
                "✅ 推荐做法：使用普通文件路径，不要在路径中使用 ':流名' 语法。",
                ["使用普通文件路径，去掉 :流名 后缀"]);
        }
        if (HasTrailingDotOrSpaceSegment(path)) {
            return CreateFinding(
                PlatformGuardCategory.PlatformSymbol,
                "windows-trailing-dot-space",
                rawPath,
                $"检测到 Windows 路径段以点或空格结尾 '{rawPath}' — Win32 会静默去掉尾部点/空格，" +
                "导致实际写入/删除路径与校验路径不一致。\n\n" +
                "✅ 推荐做法：去掉路径段末尾的点或空格，使用规范路径。",
                ["去掉路径段末尾的点或空格"]);
        }
        if (IsDriveRelativePath(path)) {
            return CreateFinding(
                PlatformGuardCategory.PlatformSymbol,
                "windows-drive-relative",
                rawPath,
                $"检测到盘符相对路径 '{rawPath}' — 'C:foo' 相对该盘当前目录解析，实际目标不确定，易误删/误写。\n\n" +
                "✅ 推荐做法：使用完整绝对路径（如 C:\\dir\\foo）或工作区相对路径 ./foo。",
                ["使用完整盘符绝对路径或 ./ 相对路径"]);
        }
        return null;
    }

    private static bool HasAlternateDataStream(string path) {
        var start = path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':' ? 2 : 0;
        return path.IndexOf(':', start) >= 0;
    }

    private static bool HasTrailingDotOrSpaceSegment(string path) {
        foreach (var segment in path.Replace('/', '\\').Split('\\')) {
            if (segment.Length == 0 || segment is "." or "..") continue;
            if (segment.EndsWith('.') || segment.EndsWith(' ')) return true;
        }
        return false;
    }

    private static bool IsDriveRelativePath(string path) {
        if (path.Length < 2 || !char.IsLetter(path[0]) || path[1] != ':') return false;
        return path.Length == 2 || path[2] is not ('\\' or '/');
    }
}
