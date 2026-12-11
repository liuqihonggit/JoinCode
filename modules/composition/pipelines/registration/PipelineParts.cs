namespace JoinCode.Pipelines;

/// <summary>
/// 管道组装的工厂零件（ADR 0182）——装配由 <c>services/pipelines-flows.yaml</c> 声明，这里只负责「怎么造」。
/// <para>
/// 服务类型是构造泛型（<c>MiddlewarePipeline&lt;T&gt;</c> / <c>StreamMiddlewarePipeline&lt;T, TEvent&gt;</c>），
/// 清单 <c>id</c> 写成 <c>service/MiddlewarePipeline&lt;ChatInitContext&gt;</c>，看 YAML 即可知道装了哪些管道，
/// 而不必在装配入口逐个读 <c>services.AddSingleton&lt;...&gt;(sp =&gt; ...)</c>。
/// </para>
/// </summary>
public static class PipelineParts {
    /// <summary>Web 上下文指标中间件（遥测服务可选）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>Web 指标中间件。</returns>
    internal static MetricsMiddleware<WebContext> CreateWebMetrics(IServiceProvider sp) =>
        new(sp.GetService<ITelemetryService>());

    /// <summary>Skill 上下文指标中间件（遥测服务可选）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>Skill 指标中间件。</returns>
    internal static MetricsMiddleware<SkillContext> CreateSkillMetrics(IServiceProvider sp) =>
        new(sp.GetService<ITelemetryService>());

    /// <summary>Code 上下文指标中间件（遥测服务可选）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>Code 指标中间件。</returns>
    internal static MetricsMiddleware<CodeContext> CreateCodeMetrics(IServiceProvider sp) =>
        new(sp.GetService<ITelemetryService>());

    /// <summary>Chat 聊天管道（Stream），装配后随 profile 切换重建。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的聊天流管道。</returns>
    public static StreamMiddlewarePipeline<ChatMiddlewareContext, ChatStreamEvent> CreateChatPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribeStreamPipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildStreamPipeline<ChatMiddlewareContext, ChatStreamEvent>(sp, "chat-pipeline"),
            "chat-pipeline");

    /// <summary>ChatInit 聊天初始化管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的初始化管道。</returns>
    public static MiddlewarePipeline<ChatInitContext> CreateChatInitPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<ChatInitContext>(sp, "chatinit-pipeline"),
            "chatinit-pipeline");

    /// <summary>ChatAdmin 管理管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的管理管道。</returns>
    public static MiddlewarePipeline<ChatAdminContext> CreateChatAdminPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<ChatAdminContext>(sp, "chatadmin-pipeline"),
            "chatadmin-pipeline");

    /// <summary>Compact 压缩管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的压缩管道。</returns>
    public static MiddlewarePipeline<CompactContext> CreateCompactPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<CompactContext>(sp, "compact-pipeline"),
            "compact-pipeline");

    /// <summary>Query 查询管道 — 追加引擎固定终点；保留限流等错误的传播语义。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>查询管道。</returns>
    public static MiddlewarePipeline<QueryMiddlewareContext> CreateQueryPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.BuildQueryPipeline(sp);

    /// <summary>Permission 权限管道（<c>ctx.Result</c> 非空即短路）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的权限管道。</returns>
    public static MiddlewarePipeline<PermissionCheckContext> CreatePermissionPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<PermissionCheckContext>(
                sp, "permission-pipeline", shortCircuit: static ctx => ctx.Result is not null),
            "permission-pipeline");

    /// <summary>Settings 设置管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的设置管道。</returns>
    public static MiddlewarePipeline<SettingsContext> CreateSettingsPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<SettingsContext>(sp, "settings-pipeline"),
            "settings-pipeline");

    /// <summary>UnifiedSpawn 统一管道（日志作用域取 Agent ObjectId）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的统一管道。</returns>
    public static MiddlewarePipeline<UnifiedSpawnContext> CreateUnifiedSpawnPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<UnifiedSpawnContext>(
                sp, "unified-spawn-pipeline", objectIdSelector: static ctx => ctx.Agent?.ObjectId ?? ObjectId.Empty),
            "unified-spawn-pipeline");

    /// <summary>AgentDispose 释放管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的释放管道。</returns>
    public static MiddlewarePipeline<AgentDisposeContext> CreateAgentDisposePipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<AgentDisposeContext>(sp, "agent-dispose-pipeline"),
            "agent-dispose-pipeline");

    /// <summary>Fork 分支管道（日志作用域取 Agent ObjectId）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的分支管道。</returns>
    public static MiddlewarePipeline<ForkContext> CreateForkPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<ForkContext>(
                sp, "fork-pipeline", objectIdSelector: static ctx => ctx.Agent?.ObjectId ?? ObjectId.Empty),
            "fork-pipeline");

    /// <summary>Web 网页管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的网页管道。</returns>
    public static MiddlewarePipeline<WebContext> CreateWebPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<WebContext>(sp, "web-pipeline"),
            "web-pipeline");

    /// <summary>Shell 命令管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的命令管道。</returns>
    public static MiddlewarePipeline<ShellPipelineContext> CreateShellPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<ShellPipelineContext>(sp, "shell-pipeline"),
            "shell-pipeline");

    /// <summary>Skill 技能管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的技能管道。</returns>
    public static MiddlewarePipeline<SkillContext> CreateSkillPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<SkillContext>(sp, "skill-pipeline"),
            "skill-pipeline");

    /// <summary>Code 代码管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的代码管道。</returns>
    public static MiddlewarePipeline<CodeContext> CreateCodePipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<CodeContext>(sp, "code-pipeline"),
            "code-pipeline");

    /// <summary>Dream 记忆整合管道（<c>ctx.Result</c> 非空即短路）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的整合管道。</returns>
    public static MiddlewarePipeline<JoinCode.Dream.Pipeline.DreamContext> CreateDreamPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<JoinCode.Dream.Pipeline.DreamContext>(
                sp, "dream-pipeline", shortCircuit: static ctx => ctx.Result is not null),
            "dream-pipeline");

    /// <summary>ToolExecution 工具执行管道（<c>ctx.IsShortCircuited</c> 即短路）。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的工具执行管道。</returns>
    public static MiddlewarePipeline<ToolExecutionContext> CreateToolExecutionPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<ToolExecutionContext>(
                sp, "tool-execution-pipeline", shortCircuit: static ctx => ctx.IsShortCircuited),
            "tool-execution-pipeline");

    /// <summary>AgentTool Agent 工具管道。</summary>
    /// <param name="sp">DI 容器。</param>
    /// <returns>已订阅重建的 Agent 工具管道。</returns>
    public static MiddlewarePipeline<AgentToolContext> CreateAgentToolPipeline(IServiceProvider sp) =>
        DataDrivenPipelineComposition.SubscribePipelineRebuild(
            sp,
            DataDrivenPipelineComposition.BuildTaskPipeline<AgentToolContext>(sp, "agent-tool-pipeline"),
            "agent-tool-pipeline");
}
