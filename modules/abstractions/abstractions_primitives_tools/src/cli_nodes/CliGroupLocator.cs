namespace JoinCode.Abstractions.Tools;

/// <summary>
/// CLI 分组可执行文件的跨平台定位器 — 开机预检与 <c>jcc tool call</c> 共用同一套查找顺序。
/// <para>
/// 平台差异只有一处：Windows 的分组 exe 带 <c>.exe</c>，macOS/Linux 不带后缀（且要求可执行位）。
/// 查找顺序：<c>JCC_TOOL_EXE_DIR</c> 平铺目录 → <c>JCC_CLI_TOOLS_DIR/&lt;组&gt;</c> → <c>&lt;jcc目录&gt;/tools/&lt;组&gt;</c>
/// → 仓库开发布局 <c>artifacts/bin/jcc_tool_&lt;组&gt;/{Debug,Release}/&lt;tfm&gt;</c> → PATH。
/// </para>
/// </summary>
public static class CliGroupLocator {
    /// <summary>平铺 exe 目录环境变量（所有分组 exe 放在同一目录）。</summary>
    public const string ExeDirEnvVar = "JCC_TOOL_EXE_DIR";

    /// <summary>工具目录树环境变量（<c>&lt;目录&gt;/&lt;组&gt;/&lt;exe&gt;</c>）。</summary>
    public const string ToolsDirEnvVar = "JCC_CLI_TOOLS_DIR";

    /// <summary>当前平台的分组可执行文件名：Windows 带 <c>.exe</c>，macOS/Linux 无后缀。</summary>
    /// <param name="exeBase">基名（不含后缀），如 <c>jcc-tool-system</c>。</param>
    /// <returns>当前平台的文件名。</returns>
    public static string ExecutableName(string exeBase) {
        ArgumentException.ThrowIfNullOrWhiteSpace(exeBase);
        return OperatingSystem.IsWindows() ? exeBase + ".exe" : exeBase;
    }

    /// <summary>按环境变量、发布目录、仓库开发布局、PATH 的顺序定位分组 exe。</summary>
    /// <param name="groupId">分组 id（如 <c>system</c>）。</param>
    /// <param name="exeBase">可执行文件基名（如 <c>jcc-tool-system</c>）。</param>
    /// <returns>解析到的绝对路径；当前机器找不到时返回 null。</returns>
    public static string? Locate(string groupId, string exeBase) {
        var flatDir = Environment.GetEnvironmentVariable(ExeDirEnvVar);
        var toolsDir = Environment.GetEnvironmentVariable(ToolsDirEnvVar);
        var repoRoot = FindRepoRoot(AppContext.BaseDirectory);
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        return LocateCore(groupId, exeBase, flatDir, toolsDir, AppContext.BaseDirectory, repoRoot, pathEnv);
    }

    /// <summary>从起始目录向上找含 <c>artifacts/bin</c> 的仓库根目录（最多 10 层）。</summary>
    /// <param name="start">起始目录。</param>
    /// <returns>仓库根目录；找不到返回 null。</returns>
    public static string? FindRepoRoot(string start) {
        if (string.IsNullOrWhiteSpace(start)) return null;
        var dir = new DirectoryInfo(start);
        for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent) {
            if (Directory.Exists(Path.Combine(dir.FullName, "artifacts", "bin")))
                return dir.FullName;
        }
        return null;
    }

    /// <summary>显式入参版定位（测试注入根目录，不读进程环境变量）。</summary>
    internal static string? LocateCore(
        string groupId,
        string exeBase,
        string? flatDir,
        string? toolsDir,
        string baseDir,
        string? repoRoot,
        string? pathEnv,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? enumerateDirectories = null) {
        var exeName = ExecutableName(exeBase);
        var exists = fileExists ?? IsExecutableFile;

        if (!string.IsNullOrWhiteSpace(flatDir)) {
            var candidate = Path.Combine(flatDir, exeName);
            if (exists(candidate)) return candidate;
        }

        if (!string.IsNullOrWhiteSpace(toolsDir)) {
            var candidate = Path.Combine(toolsDir, groupId, exeName);
            if (exists(candidate)) return candidate;
        }

        if (!string.IsNullOrWhiteSpace(baseDir)) {
            var candidate = Path.Combine(baseDir, "tools", groupId, exeName);
            if (exists(candidate)) return candidate;
        }

        if (!string.IsNullOrWhiteSpace(repoRoot)) {
            foreach (var cfg in new[] { "Debug", "Release" }) {
                var groupBin = Path.Combine(repoRoot, "artifacts", "bin", $"jcc_tool_{groupId}", cfg);
                if (enumerateDirectories is null && !Directory.Exists(groupBin)) continue;
                foreach (var tfmDir in enumerateDirectories is null ? Directory.EnumerateDirectories(groupBin) : enumerateDirectories(groupBin)) {
                    var candidate = Path.Combine(tfmDir, exeName);
                    if (exists(candidate)) return candidate;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(pathEnv)) {
            foreach (var rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) {
                var dir = rawDir.Trim().Trim('"');
                if (dir.Length == 0) continue;
                var candidate = Path.Combine(dir, exeName);
                if (exists(candidate)) return candidate;
            }
        }
        return null;
    }

    /// <summary>文件存在且（非 Windows 时）带任一可执行位；读权限位失败按存在处理，不误判缺失。</summary>
    internal static bool IsExecutableFile(string path) {
        if (!File.Exists(path)) return false;
        if (OperatingSystem.IsWindows()) return true;
        try {
            var mode = File.GetUnixFileMode(path);
            return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            return true;
        }
    }
}