namespace JoinCode.App.Modules;

/// <summary>
/// Engine 宿主工厂零件 — 供 <c>services/engine.yaml</c> 的 <c>factory:</c> 条目按名字引用（ADR 0182 / 0183）。
/// <para>
/// 宿主模块原先各自写 <c>AddHostedService</c> / <c>AddSingleton</c> lambda；把「怎么造」收进静态零件后，
/// 装配事实留在清单里，模块只负责场景入口与顺序。
/// </para>
/// </summary>
public static class EngineParts {
    /// <summary>后台家政清理服务 — 可选日志从容器取。</summary>
    /// <param name="housekeeping">家政清理业务服务。</param>
    /// <param name="fileSystem">文件系统。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="sp">容器（取可选日志）。</param>
    /// <returns>后台家政清理 HostedService。</returns>
    public static Infrastructure.Housekeeping.BackgroundHousekeepingService CreateBackgroundHousekeepingService(
        IHousekeepingService housekeeping,
        IFileSystem fileSystem,
        IClockService clock,
        IServiceProvider sp) =>
        new(housekeeping, fileSystem, clock,
            sp.GetService<ILogger<Infrastructure.Housekeeping.BackgroundHousekeepingService>>());

    /// <summary>后台实体回收服务 — 可选日志从容器取。</summary>
    /// <param name="reaper">实体回收器。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="sp">容器（取可选日志）。</param>
    /// <returns>后台实体回收 HostedService。</returns>
    public static Infrastructure.EntityReaper.BackgroundEntityReaperService CreateBackgroundEntityReaperService(
        IEntityReaper reaper,
        IClockService clock,
        IServiceProvider sp) =>
        new(reaper, clock, null,
            sp.GetService<ILogger<Infrastructure.EntityReaper.BackgroundEntityReaperService>>());

    /// <summary>斜杠命令注册表 — 构造后一次性注册全部生成命令（原 SlashCommandModule 的工厂体）。</summary>
    /// <returns>已完成命令注册的注册表。</returns>
    public static ChatCommandRegistry CreateChatCommandRegistry() {
        var registry = new ChatCommandRegistry();
        GeneratedCommandRegistration.RegisterAllChatCommands(registry);
        return registry;
    }
}
