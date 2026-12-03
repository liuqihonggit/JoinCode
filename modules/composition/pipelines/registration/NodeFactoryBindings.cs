namespace JoinCode.Pipelines;

/// <summary>
/// 节点绑定目录访问器 — 把生成器产出的静态绑定表暴露给装配层与 <c>--dump-nodes</c>。
/// <para>
/// P1（ADR 0178 D2/D4）：绑定表在 <c>resources/composition/nodes/*.yaml</c>，
/// 形如 <c>- key: chat-pipeline:chat-timing-mw</c> + <c>type: ChatTimingMiddleware</c>
/// （DI 解析）或 <c>factory: WebTimeoutNodeFactory</c>（参数化工厂）。
/// 生成器只为本程序集编译闭包能解析的条目产出代码，因此这里是「本程序集负责的节点」全集。
/// </para>
/// <para>
/// 生成物是静态清单：无反射、无运行期扫描，AOT 友好；绑定写错类型名是编译错误，
/// 不会拖到装配期才炸。
/// </para>
/// </summary>
public static class NodeFactoryBindings {
    /// <summary>绑定键（<c>consumer:nodeId</c>）→ 工厂委托。</summary>
    /// <returns>工厂序列（顺序为绑定文件字典序 + 条目声明序）。</returns>
    public static IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> Create()
        => NodeBindingCatalog_JoinCode_Pipelines.CreateFactories();

    /// <summary>绑定键 → 零件描述符（供零件目录与门禁比对类型来源）。</summary>
    public static IReadOnlyList<JoinCode.Abstractions.Parts.PartDescriptor> Parts
        => NodeBindingCatalog_JoinCode_Pipelines.Create();
}
