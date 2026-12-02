namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// 危险 PS cmdlet 分组数据 — 从内嵌 <c>resources/guard/ps_dangerous_cmdlets.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class PsDangerousCmdletData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.ps_dangerous_cmdlets.yml";

    private static readonly Lazy<PsDangerousCmdletData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PsDangerousCmdletData(
        FrozenSet<string> filePathExecution,
        FrozenSet<string> dangerousScriptBlock,
        FrozenSet<string> moduleLoading,
        FrozenSet<string> network,
        FrozenSet<string> aliasHijack,
        FrozenSet<string> wmiCim,
        FrozenSet<string> safeScriptBlock,
        FrozenSet<string> downloaderNames,
        FrozenSet<string> scheduledTask,
        FrozenSet<string> envWrite,
        FrozenSet<string> runtimeState) {
        FilePathExecution = filePathExecution;
        DangerousScriptBlock = dangerousScriptBlock;
        ModuleLoading = moduleLoading;
        Network = network;
        AliasHijack = aliasHijack;
        WmiCim = wmiCim;
        SafeScriptBlock = safeScriptBlock;
        DownloaderNames = downloaderNames;
        ScheduledTask = scheduledTask;
        EnvWrite = envWrite;
        RuntimeState = runtimeState;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PsDangerousCmdletData Default => SharedLazy.Value;

    /// <summary>接受 -FilePath 并执行脚本文件的 cmdlet。</summary>
    internal FrozenSet<string> FilePathExecution { get; }

    /// <summary>脚本块参数可执行任意代码的 cmdlet。</summary>
    internal FrozenSet<string> DangerousScriptBlock { get; }

    /// <summary>加载/执行模块代码的 cmdlet。</summary>
    internal FrozenSet<string> ModuleLoading { get; }

    /// <summary>网络 cmdlet。</summary>
    internal FrozenSet<string> Network { get; }

    /// <summary>别名/变量劫持 cmdlet。</summary>
    internal FrozenSet<string> AliasHijack { get; }

    /// <summary>WMI/CIM 进程生成 cmdlet。</summary>
    internal FrozenSet<string> WmiCim { get; }

    /// <summary>安全的脚本块消费 cmdlet。</summary>
    internal FrozenSet<string> SafeScriptBlock { get; }

    /// <summary>下载器命令名。</summary>
    internal FrozenSet<string> DownloaderNames { get; }

    /// <summary>计划任务 cmdlet。</summary>
    internal FrozenSet<string> ScheduledTask { get; }

    /// <summary>环境变量写入 cmdlet。</summary>
    internal FrozenSet<string> EnvWrite { get; }

    /// <summary>运行时状态操纵 cmdlet。</summary>
    internal FrozenSet<string> RuntimeState { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PsDangerousCmdletData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new PsDangerousCmdletData(
            ParseSet(root, "file_path_execution", source),
            ParseSet(root, "dangerous_script_block", source),
            ParseSet(root, "module_loading", source),
            ParseSet(root, "network", source),
            ParseSet(root, "alias_hijack", source),
            ParseSet(root, "wmi_cim", source),
            ParseSet(root, "safe_script_block", source),
            ParseSet(root, "downloader_names", source),
            ParseSet(root, "scheduled_task", source),
            ParseSet(root, "env_write", source),
            ParseSet(root, "runtime_state", source));
    }

    private static FrozenSet<string> ParseSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!seen.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        if (seen.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }
        return seen.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static PsDangerousCmdletData Load() {
        var assembly = typeof(PsDangerousCmdletData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
