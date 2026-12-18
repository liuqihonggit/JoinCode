namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 进程级缓存的执行语义注册表 —— 内嵌资源只解析一次（ADR 0220）。
/// <para>提示词构建、基础工具描述、工具注册表三处都要按工具名解析执行位，
/// 每处各自 <c>LoadExecutionPolicyWithToolIndexFromResources()</c> 会把 YAML 反复读进内存。</para>
/// </summary>
public static class ToolExecutionPolicyDefaults {
    private static readonly Lazy<ToolExecutionPolicy> Instance = new(
        () => NodeManifestLoader.LoadExecutionPolicyWithToolIndexFromResources(),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>唯一共享实例。</summary>
    public static ToolExecutionPolicy Current => Instance.Value;
}
