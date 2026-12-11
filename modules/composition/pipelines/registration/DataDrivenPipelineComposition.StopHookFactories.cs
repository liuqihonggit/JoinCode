namespace JoinCode.Pipelines;

/// <summary>
/// 基础 StopHook 零件工厂 — 供 <c>services/pipelines.yaml</c> 的 factory 引用。
/// <para>
/// AutoDream 的依赖必须延迟解析：McpInitModule 把插件加载后台化，本 hook 在首次查询构建管道时
/// 就构造；构造期抓 IDreamFeature 会因插件尚未加载而永久降级。每次 OnStop 尝试解析、成功即缓存。
/// </para>
/// <para>
/// TASK159：同一实例注册三个身份（自身 / IQueryStopHook / IStopHookBackgroundWork），
/// 后两个工厂都返回已注册的单例，避免「排空看到另一个没有在途任务的对象」。
/// </para>
/// </summary>
public static partial class DataDrivenPipelineComposition {
    /// <summary>创建 AutoDream StopHook 主实例。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>AutoDream 停止钩子。</returns>
    internal static AutoDreamStopHook CreateAutoDreamStopHook(IServiceProvider sp) =>
        new(() => ResolveAutoDreamTrigger(sp), sp.GetService<ILogger<AutoDreamStopHook>>());

    /// <summary>转发到已注册的 AutoDream StopHook 单例。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>查询停止钩子接口。</returns>
    internal static Core.Query.StopHooks.IQueryStopHook ResolveQueryStopHook(IServiceProvider sp) =>
        sp.GetRequiredService<AutoDreamStopHook>();

    /// <summary>转发到已注册的 AutoDream StopHook 单例。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>停止钩子后台排空接口。</returns>
    internal static Core.Query.StopHooks.IStopHookBackgroundWork ResolveStopHookBackgroundWork(IServiceProvider sp) =>
        sp.GetRequiredService<AutoDreamStopHook>();
}