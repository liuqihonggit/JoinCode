namespace Core.Security.Platform;

/// <summary>
/// 平台护栏契约 — 路由表 <c>map[PlatformOs, IPlatformGuard]</c> 的值类型（ADR 0237）。
/// <para>每种平台一个子类（WindowsPlatformGuard / MacOsPlatformGuard / LinuxPlatformGuard），
/// 共享扫描与判定模板在 <see cref="PlatformGuardBase"/>，平台差异由数据规则与钩子覆盖。</para>
/// </summary>
public interface IPlatformGuard {
    /// <summary>本护栏负责的平台。</summary>
    PlatformOs Kind { get; }

    /// <summary>平台展示名（Windows / macOS / Linux）。</summary>
    string DisplayName { get; }

    /// <summary>评估一条完整命令文本；命中平台护栏返回判定结果，放行返回 null。</summary>
    /// <param name="context">评估上下文（命令、工作目录、执行器类型）。</param>
    /// <returns>命中的判定结果；未命中返回 null。</returns>
    PlatformGuardFinding? Evaluate(PlatformGuardContext context);

    /// <summary>评估单个文件路径（结构化文件工具写入/删除目标）；命中返回判定结果，放行返回 null。</summary>
    /// <param name="path">待写入/删除的路径。</param>
    /// <returns>命中的判定结果；未命中返回 null。</returns>
    PlatformGuardFinding? EvaluatePath(string path);
}
