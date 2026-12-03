namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS cmdlet 路径参数配置 — 与 TS CMDLET_PATH_CONFIG 1:1 对齐
/// 定义每个 cmdlet 的路径参数、开关参数、值参数等
/// </summary>
public sealed class PsCmdletPathConfig {
    /// <summary>操作类型</summary>
    public required FileOperationType OperationType { get; init; }

    /// <summary>接受文件路径的参数名（需验证）</summary>
    public required FrozenSet<string> PathParams { get; init; }

    /// <summary>开关参数（不消费下一个参数）</summary>
    public required FrozenSet<string> KnownSwitches { get; init; }

    /// <summary>接受值但非路径的参数（消费下一个参数但不做路径验证）</summary>
    public required FrozenSet<string> KnownValueParams { get; init; }

    /// <summary>仅接受叶子文件名的路径参数</summary>
    public FrozenSet<string> LeafOnlyPathParams { get; init; } = FrozenSet.ToFrozenSet<string>([], StringComparer.OrdinalIgnoreCase);

    /// <summary>跳过的前导位置参数数量</summary>
    public int PositionalSkip { get; init; }

    /// <summary>是否为可选写操作（无路径参数时仅为管道输出）</summary>
    public bool OptionalWrite { get; init; }
}

/// <summary>
/// PS cmdlet 路径配置注册表 — 与 TS CMDLET_PATH_CONFIG 1:1 对齐。
/// <para>规则数据来自 <c>resources/guard/ps_cmdlet_paths.yml</c>（<see cref="PsCmdletPathData"/>），此处只做别名解析与查表。</para>
/// </summary>
public static partial class PsCmdletPathRegistry {
    /// <summary>
    /// 查找 cmdlet 路径配置
    /// </summary>
    public static bool TryGetConfig(string cmdletName, [NotNullWhen(true)] out PsCmdletPathConfig? config) {
        return Registry.TryGetValue(PsAliases.ResolveToCanonical(cmdletName), out config);
    }

    private static FrozenDictionary<string, PsCmdletPathConfig> Registry => PsCmdletPathData.Default.Cmdlets;
}
