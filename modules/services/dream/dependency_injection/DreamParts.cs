namespace JoinCode.Dream.DependencyInjection;

/// <summary>
/// Dream 插件装配的工厂零件（ADR 0183 批次⑧）——注册内容由 services/dream.yaml 的 dream-core 场景声明。
/// </summary>
public static class DreamParts {
    /// <summary>
    /// 做梦配置 — 未注册 <see cref="WorkflowConfig"/> 时保持插件档默认，
    /// 注册时桥接 <c>AutoMemoryEnabled</c> / <c>AutoDreamEnabled</c>（B 类配置桥）。
    /// </summary>
    /// <param name="services">插件容器。</param>
    /// <returns>做梦配置。</returns>
    public static AutoDreamConfig CreateAutoDreamConfig(IServiceProvider services) {
        var config = AutoDreamConfigBuilder.Create()
            .WithMinSessions(2)
            .Build();

        var workflow = services.GetService<WorkflowConfig>();
        if (workflow is not null) {
            config = config with {
                AutoMemoryEnabled = workflow.AutoMemoryEnabled,
                Enabled = workflow.AutoDreamEnabled,
            };
        }

        return config;
    }

    /// <summary>
    /// 插件容器的物理文件系统 — 独立 ServiceProvider 看不到主容器的 misc_io 环境切换。
    /// </summary>
    /// <returns>物理文件系统。</returns>
    public static IFileSystem CreatePhysicalFileSystem() => new IO.FileSystem.PhysicalFileSystem();
}
