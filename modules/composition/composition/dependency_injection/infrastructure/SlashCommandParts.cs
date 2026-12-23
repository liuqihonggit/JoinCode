namespace Core.DependencyInjection;

/// <summary>
/// 斜杠命令装配的工厂零件（ADR 0182）——装配由 services/di.yaml 的 slash-commands 场景声明，这里只负责「怎么造」。
/// </summary>
public static class SlashCommandParts {
    /// <summary>
    /// <see cref="ISlashCommandRegistry"/> 别名 — 指向宿主注册的 <see cref="ChatCommandRegistry"/> 单例。
    /// <para>
    /// 注册表本身由宿主模块按需构造（CLI 的 CliModule、GUI/TUI 的 SlashCommandModule 各自在工厂里做命令全量注册），
    /// 这里只提供「查询接口 → 具体注册表」的转发，避免两个宿主各写一行等价的 lambda。
    /// </para>
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>斜杠命令注册表（以查询接口视角返回）。</returns>
    public static ISlashCommandRegistry CreateSlashCommandRegistry(IServiceProvider services) =>
        services.GetRequiredService<ChatCommandRegistry>();

    /// <summary>
    /// <see cref="JoinCode.Abstractions.Interfaces.ICommandRegistry"/> 别名 — 指向宿主注册的 <see cref="ChatCommandRegistry"/> 单例。
    /// 插件命令注册钩子（如 Dream 的 /dream、/dream-tasks）经此写入与 TUI/CLI 相同的命令表。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <returns>插件可写命令注册表。</returns>
    public static JoinCode.Abstractions.Interfaces.ICommandRegistry CreateCommandRegistry(IServiceProvider services) =>
        services.GetRequiredService<ChatCommandRegistry>();
}
