namespace Core.Prompts.Sections;

/// <summary>
/// Shell信息部分 - 关于当前Shell的说明
/// 从 SystemActuatorInfos 通用集合遍历，新增 SystemActuatorKind 无需改此代码
/// </summary>
[PromptSection(Name = "shell_info", IsDynamic = true)]
public static class ShellInfoSection {
    /// <summary>
    /// 创建 Shell 信息提示词部分。
    /// </summary>
    /// <returns>动态系统提示词部分。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Dynamic("shell_info", () => {
            var config = PromptConfigSnapshot.Current;
            var lines = new List<string>();

            var shellInfos = config.ShellInfos;

            if (shellInfos is not null && shellInfos.Count > 0) {
                foreach (var kvp in shellInfos) {
                    var info = kvp.Value;
                    var line = info.Kind == SystemActuatorKind.Bash && info.Version == "cmd-fallback"
                        ? SectionResources.RenderBlock("shell_info", "bash_cmd_fallback",
                            ("bash", ShellToolNameEnumConstants.Bash))
                        : info.Kind == SystemActuatorKind.PowerShell
                            ? FormatPowerShellEntry(info)
                            : FormatEntry(info);
                    lines.Add(line);
                }

                if (shellInfos.TryGetValue(SystemActuatorKind.PowerShell, out var psInfo) && !psInfo.DisplayName.Contains("Core")) {
                    lines.Add(SectionResources.Block("shell_info", "powershell_51_warning"));
                }
            } else {
                var shell = Environment.GetEnvironmentVariable("SHELL");
                if (!string.IsNullOrEmpty(shell)) {
                    var shellName = shell.Contains("zsh") ? "zsh" :
                                    shell.Contains("bash") ? "bash" :
                                    shell.Contains("powershell") ? "powershell" :
                                    shell.Contains("cmd") ? "cmd" : shell;
                    lines.Add(SectionResources.RenderBlock("shell_info", "shell_line", ("shell_name", shellName)));
                } else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                    var comspec = Environment.GetEnvironmentVariable("COMSPEC");
                    lines.Add(string.IsNullOrEmpty(comspec)
                        ? SectionResources.Block("shell_info", "shell_cmd_default")
                        : SectionResources.RenderBlock("shell_info", "shell_windows_default",
                            ("shell_name", Path.GetFileName(comspec))));
                } else {
                    lines.Add(SectionResources.Block("shell_info", "shell_unknown"));
                }
            }

            return string.Join(Environment.NewLine, lines);
        });
    }

    private static string FormatEntry(SystemActuatorInfo info)
        => string.IsNullOrEmpty(info.ShellPath)
            ? SectionResources.RenderBlock("shell_info", "entry", ("display_name", info.DisplayName))
            : SectionResources.RenderBlock("shell_info", "entry_with_path",
                ("display_name", info.DisplayName), ("shell_path", info.ShellPath));

    private static string FormatPowerShellEntry(SystemActuatorInfo info)
        => string.IsNullOrEmpty(info.ShellPath)
            ? SectionResources.RenderBlock("shell_info", "entry", ("display_name", info.DisplayName))
            : SectionResources.RenderBlock("shell_info", "entry_with_path",
                ("display_name", info.DisplayName), ("shell_path", info.ShellPath));
}