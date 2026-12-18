namespace JoinCode.ChatCommands;

/// <summary>
/// /env 命令 — 对齐 TS env/index.js
/// TS 中此命令为 stub（isEnabled: false），C# 实现了完整的环境变量查看
/// 对齐内容：环境变量列表+过滤+敏感值脱敏
/// 架构差异：TS 未实现，C# 扩展实现了过滤、格式化与密钥脱敏
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Env, Description = "显示环境变量", Usage = "/env [filter]", Category = ChatCommandCategory.Config, ArgumentHint = "[filter]", IsAvailableWithoutLogin = true)]
[ChatCommandArg("filter", Type = "string", Description = "环境变量名过滤关键词")]
public sealed class EnvCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /env 命令 — 显示环境变量列表
    /// 支持按名称过滤，敏感值脱敏，超长值自动截断显示
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var filter = ChatCommandBase.GetNormalizedArgs(context);
        if (ChatCommandBase.IsHelpFlag(filter)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /env JCC（按变量名过滤，敏感值自动脱敏）");
            return Task.FromResult(ChatCommandResult.Continue());
        }
        var allVars = Environment.GetEnvironmentVariables();

        IEnumerable<System.Collections.DictionaryEntry> filtered;

        if (string.IsNullOrEmpty(filter)) {
            TerminalHelper.WriteLine($"{TerminalColors.Primary}环境变量 ({allVars.Count}){AnsiStyleEnumConstants.Reset}");
            TerminalHelper.NewLine();
            filtered = allVars.Cast<System.Collections.DictionaryEntry>()
                .OrderBy(e => e.Key.ToString(), StringComparer.OrdinalIgnoreCase);
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Primary}环境变量 (过滤: \"{filter}\"){AnsiStyleEnumConstants.Reset}");
            TerminalHelper.NewLine();
            // 只按名称过滤（与参数声明一致）：按值匹配会把 PATH 等包含关键字的无关变量带出来
            filtered = allVars.Cast<System.Collections.DictionaryEntry>()
                .Where(e => e.Key.ToString()?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true)
                .OrderBy(e => e.Key.ToString(), StringComparer.OrdinalIgnoreCase);
        }

        var shown = 0;
        var masked = 0;
        foreach (var entry in filtered) {
            var name = entry.Key.ToString() ?? "";
            var value = entry.Value?.ToString() ?? "";
            if (IsSensitiveName(name) && value.Length > 0) {
                value = MaskSensitiveValue(value);
                masked++;
            } else if (value.Length > 120) {
                value = value.SafeTruncate(117);
            }

            TerminalHelper.WriteLine($"  {TerminalColors.Accent}{name}{AnsiStyleEnumConstants.Reset}={value}");
            shown++;
        }

        if (shown == 0) {
            TerminalHelper.WriteLine($"  {TerminalColors.Muted}没有匹配的环境变量{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.NewLine();
            var maskedNote = masked > 0 ? $"（{masked} 个敏感值已脱敏）" : "";
            TerminalHelper.WriteLine($"{TerminalColors.Muted}共 {shown} 个环境变量{maskedNote}{AnsiStyleEnumConstants.Reset}");
            // 90+ 行的输出翻找困难：明确给出按名过滤这条路（只按名字匹配，避免按值带出无关变量）
            if (string.IsNullOrEmpty(filter))
                TerminalHelper.WriteLine($"{TerminalColors.Muted}用 /env <关键词> 按名称过滤（如 /env JCC）{AnsiStyleEnumConstants.Reset}");
        }

        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static readonly string[] SensitiveNameFragments = ["KEY", "SECRET", "TOKEN", "PASSWORD", "PASSWD", "CREDENTIAL", "AUTH"];

    /// <summary>
    /// 变量名是否指向敏感凭据（API Key / Token / 密码等）— 输出前必须脱敏，避免 /env 泄露明文密钥。
    /// <para>AK/SK（云厂商 Access Key / Secret Key）常以 <c>_AK</c>/<c>_SK</c> 结尾且不含 Key 字样，
    /// 按后缀单独识别；不能按裸子串匹配 —— <c>TASK</c>/<c>DISK</c> 会被误伤。</para>
    /// </summary>
    internal static bool IsSensitiveName(string name) =>
        SensitiveNameFragments.Any(fragment => name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
        || name.EndsWith("_AK", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("_SK", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 脱敏值 — 保留首尾 4 字符便于识别是哪个密钥，中间以 *** 替代；过短的值整体隐藏。
    /// </summary>
    internal static string MaskSensitiveValue(string value) =>
        value.Length <= 12 ? "***" : string.Concat(value.AsSpan(0, 4), "***", value.AsSpan(value.Length - 4));
}