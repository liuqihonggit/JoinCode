
namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PowerShell 权限模式验证。
/// 检查命令是否应基于当前权限模式自动允许。
/// 在 Auto 模式下，文件系统修改的 PS cmdlet 自动允许。
/// 对齐 TS: src/tools/PowerShellTool/modeValidation.ts
/// </summary>
public static class PsModeValidation {
    /// <summary>
    /// acceptEdits 模式下自动允许的文件系统修改 cmdlet（小写，规范名）— 委托 <c>resources/guard/ps_mode_validation.yml</c>
    /// <para>仅包含简单写入 cmdlet（第一个位置参数 = -Path），复杂 cmdlet 需要询问</para>
    /// </summary>
    private static readonly FrozenSet<string> AcceptEditsAllowedCmdlets =
        PsModeValidationData.Default.AcceptEditsAllowedCmdlets;

    /// <summary>
    /// New-Item -ItemType 值中创建文件系统链接的类型 — 委托 <c>resources/guard/ps_mode_validation.yml</c>
    /// <para>符号链接、junction 和硬链接都重定向路径解析</para>
    /// </summary>
    private static readonly FrozenSet<string> LinkItemTypes = PsModeValidationData.Default.LinkItemTypes;

    /// <summary>
    /// 改变当前目录的 cmdlet（小写，规范名）— 委托 <c>resources/guard/ps_mode_validation.yml</c>
    /// </summary>
    private static readonly FrozenSet<string> CwdChangingCmdlets = PsModeValidationData.Default.CwdChangingCmdlets;

    /// <summary>
    /// PS cmdlet 常见别名 → 规范名映射 — 委托 <c>resources/guard/ps_mode_validation.yml</c>
    /// </summary>
    private static readonly FrozenDictionary<string, string> CommonAliases =
        PsModeValidationData.Default.CommonAliases;

    /// <summary>
    /// 安全输出 cmdlet（不影响语义，可跳过检查）— 委托 <c>resources/guard/ps_mode_validation.yml</c>
    /// </summary>
    private static readonly FrozenSet<string> SafeOutputCmdlets = PsModeValidationData.Default.SafeOutputCmdlets;

    /// <summary>
    /// 解析 cmdlet 别名为规范名
    /// </summary>
    public static string ResolveToCanonical(string name) {
        return CommonAliases.TryGetValue(name, out var canonical) ? canonical : name.ToLowerInvariant();
    }

    /// <summary>
    /// 判断 cmdlet 是否为 acceptEdits 模式下自动允许的写入 cmdlet
    /// </summary>
    public static bool IsAcceptEditsAllowedCmdlet(string name) {
        var canonical = ResolveToCanonical(name);
        return AcceptEditsAllowedCmdlets.Contains(canonical);
    }

    /// <summary>
    /// 判断 cmdlet 是否改变当前目录
    /// </summary>
    public static bool IsCwdChangingCmdlet(string name) {
        return CwdChangingCmdlets.Contains(name) ||
               CwdChangingCmdlets.Contains(ResolveToCanonical(name));
    }

    /// <summary>
    /// 判断命令是否创建符号链接。
    /// 检测 New-Item -ItemType SymbolicLink/Junction/HardLink。
    /// 链接会毒化后续路径解析: 通过链接的相对路径解析到链接目标，而非验证器所见。
    /// </summary>
    public static bool IsSymlinkCreatingCommand(string commandName, string[] args) {
        var canonical = ResolveToCanonical(commandName);
        if (canonical != "new-item") return false;

        for (var i = 0; i < args.Length; i++) {
            var raw = args[i];
            if (string.IsNullOrEmpty(raw)) continue;

            // 规范化 unicode 短划线前缀和正斜杠
            var normalized = IsDashChar(raw[0]) || raw[0] == '/'
                ? "-" + raw[1..]
                : raw;

            var lower = normalized.ToLowerInvariant();

            // 分割冒号绑定值: -it:SymbolicLink → param='-it', val='symboliclink'
            var colonIdx = lower.IndexOf(':', 1);
            var paramRaw = colonIdx > 0 ? lower[..colonIdx] : lower;

            // 去除反引号转义: -Item`Type → -ItemType
            var param = paramRaw.Replace("`", "");

            if (!IsItemTypeParamAbbrev(param)) continue;

            var rawVal = colonIdx > 0
                ? lower[(colonIdx + 1)..]
                : (i + 1 < args.Length ? args[i + 1]?.ToLowerInvariant() ?? "" : "");

            // 去除反引号和引号
            var val = rawVal.Replace("`", "").Trim('"', '\'');

            if (LinkItemTypes.Contains(val)) return true;
        }

        return false;
    }

    /// <summary>
    /// 检查命令是否应基于当前权限模式不同处理。
    /// acceptEdits 模式下自动允许文件系统修改的 PS cmdlet。
    /// </summary>
    /// <param name="command">PS 命令文本</param>
    /// <param name="mode">当前权限模式</param>
    /// <returns>验证结果</returns>
    public static ShellPermissionCheckResult CheckPermissionMode(string command, string mode) {
        if (mode is not null && (mode.Equals(PermissionMode.Bypass.ToValue(), StringComparison.OrdinalIgnoreCase))) {
            return new ShellPermissionCheckResult(PermissionBehavior.Passthrough, "Mode is handled in main permission flow");
        }

        if (mode != PermissionMode.Auto.ToValue()) {
            return new ShellPermissionCheckResult(PermissionBehavior.Passthrough, "No mode-specific validation required");
        }

        if (string.IsNullOrWhiteSpace(command)) {
            return new ShellPermissionCheckResult(PermissionBehavior.Passthrough, "Empty command");
        }

        var segments = command.Split(';', '|', StringSplitOptions.RemoveEmptyEntries);

        ScanCompoundRisks(segments, out var hasCdCommand, out var hasSymlinkCreate, out var hasWriteCommand);

        if (hasCdCommand && hasWriteCommand) {
            return new ShellPermissionCheckResult(
                PermissionBehavior.Passthrough,
                "Compound command contains a directory-changing command with a write operation — cannot auto-allow because path validation uses stale cwd");
        }

        if (hasSymlinkCreate) {
            return new ShellPermissionCheckResult(
                PermissionBehavior.Passthrough,
                "Compound command creates a filesystem link — cannot auto-allow because path validation cannot follow just-created links");
        }

        var unsupported = FindUnsupportedSegment(segments);
        if (unsupported is not null) {
            return new ShellPermissionCheckResult(
                PermissionBehavior.Passthrough,
                $"No mode-specific handling for '{unsupported}' in acceptEdits mode");
        }

        return new ShellPermissionCheckResult(PermissionBehavior.Allow, "Auto-allowed in acceptEdits mode");
    }

    private static void ScanCompoundRisks(string[] segments, out bool hasCdCommand, out bool hasSymlinkCreate, out bool hasWriteCommand) {
        hasCdCommand = false;
        hasSymlinkCreate = false;
        hasWriteCommand = false;
        foreach (var segment in segments) {
            var trimmed = segment.Trim();
            var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) continue;

            var cmdName = StripCallOperators(tokens[0]).ToLowerInvariant();

            if (IsCwdChangingCmdlet(cmdName)) hasCdCommand = true;
            if (IsSymlinkCreatingCommand(cmdName, tokens[1..])) hasSymlinkCreate = true;
            if (IsAcceptEditsAllowedCmdlet(cmdName)) hasWriteCommand = true;
        }
    }

    private static string? FindUnsupportedSegment(string[] segments) {
        foreach (var segment in segments) {
            var trimmed = segment.Trim();
            var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) continue;

            var cmdName = StripCallOperators(tokens[0]).ToLowerInvariant();

            if (SafeOutputCmdlets.Contains(cmdName) || SafeOutputCmdlets.Contains(ResolveToCanonical(cmdName))) {
                continue;
            }

            if (!IsAcceptEditsAllowedCmdlet(cmdName)) return cmdName;
        }

        return null;
    }

    /// <summary>
    /// 去除 PS 调用运算符: &amp; "cmd", . "cmd"
    /// </summary>
    private static string StripCallOperators(string token) {
        if (token is "&" or ".") return "";
        return token;
    }

    /// <summary>
    /// 检查参数是否为 -ItemType/-Type 的缩写
    /// 最小前缀: -it（避免与其他 New-Item 参数冲突）, -ty（避免 -t 与 -Target 冲突）
    /// </summary>
    private static bool IsItemTypeParamAbbrev(string param) {
        if (param.Length < 3) return false;
        return "-itemtype".StartsWith(param, StringComparison.OrdinalIgnoreCase) ||
               "-type".StartsWith(param, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDashChar(char c) =>
        c == '\u2013' || c == '\u2014' || c == '\u2015' || c == '-';
}