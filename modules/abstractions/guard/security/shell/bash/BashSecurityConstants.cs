namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// Bash 语义安全检查词表 — 委托内嵌 <c>resources/guard/bash_security.yml</c>（唯一数据源，加载器 <see cref="BashSecurityData"/>）。
/// </summary>
public static class BashSecurityConstants {
    /// <summary>会执行/间接执行代码的内建命令。</summary>
    public static FrozenSet<string> EvalLikeBuiltins => BashSecurityData.Default.EvalLikeBuiltins;

    /// <summary>Zsh 特有危险内建命令。</summary>
    public static FrozenSet<string> ZshDangerousBuiltins => BashSecurityData.Default.ZshDangerousBuiltins;

    /// <summary>Shell 关键字（非命令名）。</summary>
    public static FrozenSet<string> ShellKeywords => BashSecurityData.Default.ShellKeywords;

    /// <summary>test 的下标求值标志。</summary>
    public static FrozenSet<string> SubscriptEvalFlagsTest => BashSecurityData.Default.SubscriptEvalFlags["test"];

    /// <summary>printf 的下标求值标志。</summary>
    public static FrozenSet<string> SubscriptEvalFlagsPrintf => BashSecurityData.Default.SubscriptEvalFlags["printf"];

    /// <summary>wait 的下标求值标志。</summary>
    public static FrozenSet<string> SubscriptEvalFlagsWait => BashSecurityData.Default.SubscriptEvalFlags["wait"];

    /// <summary>算术比较运算符。</summary>
    public static FrozenSet<string> TestArithCmpOps => BashSecurityData.Default.TestArithCmpOps;

    /// <summary>裸下标名称内建命令。</summary>
    public static FrozenSet<string> BareSubscriptNameBuiltins => BashSecurityData.Default.BareSubscriptNameBuiltins;

    /// <summary>read 数据标志。</summary>
    public static FrozenSet<string> ReadDataFlags => BashSecurityData.Default.ReadDataFlags;

    /// <summary>允许读取的环境变量。</summary>
    public static FrozenSet<string> SafeEnvVars => BashSecurityData.Default.SafeEnvVars;

    /// <summary>特殊变量名。</summary>
    public static FrozenSet<string> SpecialVarNames => BashSecurityData.Default.SpecialVarNames;

    /// <summary>结构节点类型。</summary>
    public static FrozenSet<string> StructuralTypes => BashSecurityData.Default.StructuralTypes;

    /// <summary>分隔符节点类型。</summary>
    public static FrozenSet<string> SeparatorTypes => BashSecurityData.Default.SeparatorTypes;

    /// <summary>声明类命令。</summary>
    public static FrozenSet<string> DeclarationCommands => BashSecurityData.Default.DeclarationCommands;

    /// <summary>
    /// 安全包装命令集合 — timeout/time/nice/nohup/stdbuf/env
    /// 这些命令仅修饰后续命令,不改变语义,安全检查时需剥离
    /// </summary>
    public static FrozenSet<string> SafeWrapperCommands => BashSecurityData.Default.SafeWrapperCommands;

    /// <summary>检查参数数组是否包含 exec 标志（-e 或 -s）。</summary>
    /// <param name="a">参数数组。</param>
    public static bool HasExecFlag(string[] a) {
        for (var i = 1; i < a.Length; i++) {
            if (a[i].Length > 1 && a[i].StartsWith('-')) {
                for (var j = 1; j < a[i].Length; j++) {
                    if (a[i][j] is 'e' or 's') return true;
                }
            }
        }
        return false;
    }

    /// <summary>检查 compgen 命令是否包含危险标志（-C/-F/-W，会执行命令）。</summary>
    /// <param name="a">参数数组。</param>
    public static bool HasCompgenDangerFlag(string[] a) {
        for (var i = 1; i < a.Length; i++) {
            if (a[i].Length > 1 && a[i].StartsWith('-') && a[i][1] != '-') {
                for (var j = 1; j < a[i].Length; j++) {
                    if (a[i][j] is 'C' or 'F' or 'W') return true;
                }
            }
        }
        return false;
    }
}
