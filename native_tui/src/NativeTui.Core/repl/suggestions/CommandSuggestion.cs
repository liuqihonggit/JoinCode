namespace NativeTui.Core.Repl;

/// <summary>补全建议条目类型（TASK418 — 类型图标列映射用；默认命令，宿主未注入时渲染层按参数模式兜底判定）。</summary>
public enum SuggestKind : byte
{
    /// <summary>斜杠命令（默认）。</summary>
    Command = 0,

    /// <summary>@ 文件相对路径。</summary>
    File = 1,

    /// <summary>命令静态参数值（theme 的 dark/light/auto 等）。</summary>
    Argument = 2,

    /// <summary>shell 可执行命令（bash 模式 PATH 补全）。</summary>
    Shell = 3,
}

/// <summary>斜杠命令建议项 — 宿主注入的纯数据（name 不含 / 前缀），NativeTui.Core 零依赖桥接形态。</summary>
/// <param name="Name">命令名（不含 /）。</param>
/// <param name="Description">单行描述（建议列表右列）。</param>
/// <param name="Aliases">别名（精确/前缀/子序列切名匹配用）。</param>
/// <param name="IsHidden">隐藏命令（默认不参与建议，输入全名时前插）。</param>
/// <param name="ArgumentHint">参数提示（命令后空格时显示的单条提示，如 "model-id"；无静态参数清单的命令用）。</param>
/// <param name="Arguments">静态参数值清单（如 theme 的 dark/light/auto — 参数模式前缀过滤用；null 视为空）。</param>
/// <param name="Source">命令来源（空查询分组视图分组用 — builtin/user/project/policy；默认内置，宿主接线时注入）。</param>
/// <param name="IsAvailableWithoutLogin">是否无需登录即可执行（本地诊断/会话管理等命令）。</param>
/// <param name="NestedArguments">多 token 参数值域（键 = 当前 token 之前的参数序列，如 "set" / "enable" / "events subscribe"，值 = 下一 token 候选；TASK407 斜杠命令参数补全）。</param>
/// <param name="FlagArguments">选项名候选（以 - 开头，如 -t / --transport；当前 token 为选项时投影，TASK407 §7 遗留缺口）。</param>
/// <param name="FlagValueArguments">选项值域（键 = 选项 token，如 -t / --transport，值 = 该选项接受的取值清单；大小写不敏感）。</param>
/// <param name="Kind">条目类型（TASK418 — 类型图标列映射；默认 <see cref="SuggestKind.Command"/>，旧调用方零破坏）。</param>
public sealed record CommandSuggestion(
    string Name,
    string Description,
    string[] Aliases,
    bool IsHidden,
    string ArgumentHint = "",
    string[]? Arguments = null,
    CommandSource Source = CommandSource.Builtin,
    bool IsAvailableWithoutLogin = false,
    IReadOnlyDictionary<string, string[]>? NestedArguments = null,
    string[]? FlagArguments = null,
    IReadOnlyDictionary<string, string[]>? FlagValueArguments = null,
    SuggestKind Kind = SuggestKind.Command)
{
    /// <summary>静态参数值清单（null 安全化 — 空数组）。</summary>
    public string[] ArgumentValues => Arguments ?? [];

    /// <summary>按前置参数序列取下一 token 候选（大小写不敏感；缺失返回 null）。</summary>
    public string[]? NestedArgumentsFor(string precedingTokens)
    {
        if (NestedArguments is null)
        {
            return null;
        }

        foreach (var pair in NestedArguments)
        {
            if (pair.Key.Equals(precedingTokens, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    /// <summary>按选项 token 取该选项的值域（大小写不敏感；缺失返回 null）。</summary>
    public string[]? FlagValueFor(string flag)
    {
        if (FlagValueArguments is null)
        {
            return null;
        }

        foreach (var pair in FlagValueArguments)
        {
            if (pair.Key.Equals(flag, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }
}
