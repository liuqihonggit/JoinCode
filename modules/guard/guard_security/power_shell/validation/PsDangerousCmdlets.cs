namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// 危险 PS cmdlet 常量集 — 与 TS dangerousCmdlets.ts 1:1 对齐
/// <para>分组数据来自 <c>resources/guard/ps_dangerous_cmdlets.yml</c>（加载器 <see cref="PsDangerousCmdletData"/>），增删 cmdlet 只改 yml。</para>
/// </summary>
public static partial class PsDangerousCmdlets {
    /// <summary>
    /// 接受 -FilePath 并执行脚本文件的 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> FilePathExecution = PsDangerousCmdletData.Default.FilePathExecution;

    /// <summary>
    /// 脚本块参数可执行任意代码的 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> DangerousScriptBlock = PsDangerousCmdletData.Default.DangerousScriptBlock;

    /// <summary>
    /// 加载/执行模块代码的 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> ModuleLoading = PsDangerousCmdletData.Default.ModuleLoading;

    /// <summary>
    /// 网络 cmdlet — 通配符规则可导致数据泄露/下载
    /// </summary>
    public static readonly FrozenSet<string> Network = PsDangerousCmdletData.Default.Network;

    /// <summary>
    /// 别名/变量劫持 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> AliasHijack = PsDangerousCmdletData.Default.AliasHijack;

    /// <summary>
    /// WMI/CIM 进程生成 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> WmiCim = PsDangerousCmdletData.Default.WmiCim;

    /// <summary>
    /// 安全的脚本块消费 cmdlet（过滤/输出，非执行）
    /// </summary>
    public static readonly FrozenSet<string> SafeScriptBlock = PsDangerousCmdletData.Default.SafeScriptBlock;

    /// <summary>
    /// 下载器命令名
    /// </summary>
    public static readonly FrozenSet<string> DownloaderNames = PsDangerousCmdletData.Default.DownloaderNames;

    /// <summary>
    /// 计划任务 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> ScheduledTask = PsDangerousCmdletData.Default.ScheduledTask;

    /// <summary>
    /// 环境变量写入 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> EnvWrite = PsDangerousCmdletData.Default.EnvWrite;

    /// <summary>
    /// 运行时状态操纵 cmdlet
    /// </summary>
    public static readonly FrozenSet<string> RuntimeState = PsDangerousCmdletData.Default.RuntimeState;
}
