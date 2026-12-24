namespace JoinCode.App.Modules;

/// <summary>
/// 插件工厂目录 — 插件 id → 编译期固定的加载委托（TASK169 P4）。
/// <para>
/// 加载清单的唯一真相是 <c>resources/composition/plugins.yaml</c>：本类的 <c>Factories</c>
/// 由源生成器 <c>PluginCatalogGenerator</c> 从 YAML 生成，代码里不再手写第二份 id/type 映射。
/// </para>
/// <para>
/// 为什么不是反射：插件类型与 <see cref="PluginManifest"/> 的 <c>type</c> 字段只做声明式对账，
/// 真正加载走这里的泛型委托，NativeAOT 剪裁后仍可解析；字符串反射构造泛型插件在 AOT 下会失效。
/// </para>
/// </summary>
internal static partial class CapabilityPluginCatalog {
    /// <summary>全部已登记工厂（门禁与诊断用）。</summary>
    internal static IReadOnlyCollection<PluginFactory> All => Factories.Values;

    /// <summary>按插件 id 查工厂。</summary>
    /// <param name="pluginId">插件 id。</param>
    /// <param name="factory">命中的工厂；未登记时为 <see langword="null"/>。</param>
    /// <returns>已登记返回 <see langword="true"/>。</returns>
    internal static bool TryGet(PluginId pluginId, [NotNullWhen(true)] out PluginFactory? factory) =>
        Factories.TryGetValue(pluginId.Value, out factory);

    private static async Task LoadAsync<TPlugin>(IServiceProvider services, CancellationToken ct)
        where TPlugin : class, IWorkflowPlugin, new() {
        var pluginManager = services.GetRequiredService<IPluginManager>();
        await pluginManager.LoadWorkflowPluginAsync<TPlugin>(ct).ConfigureAwait(false);
    }
}

/// <summary>
/// 插件工厂条目 — id、类型全名（与 YAML 的 type 对账）、加载委托。
/// </summary>
/// <param name="Id">插件 id。</param>
/// <param name="TypeName">插件类型全名。</param>
/// <param name="Load">加载委托（DI 解析 + 插件管理器装载）。</param>
internal sealed record PluginFactory(
    string Id,
    string TypeName,
    Func<IServiceProvider, CancellationToken, Task> Load);
