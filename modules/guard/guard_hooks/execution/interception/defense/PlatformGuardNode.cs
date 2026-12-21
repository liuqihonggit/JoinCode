namespace Core.Hooks.Execution.Interception.Defense;

/// <summary>
/// 平台护栏 node — 独立公共对象，委托路由表选中的平台护栏（Windows/macOS/Linux）判定命令或路径。
/// <para>
/// 消费点：① Bash 防御链 <c>platform-guard</c> 步骤（取代原 Windows 专用的 retained-device 步骤）；
/// ② 写入防御链 <c>reject-platform-path</c> 步骤；③ 删除路径策略 <c>DeletionPathPolicy</c>。
/// </para>
/// </summary>
public sealed class PlatformGuardNode {
    private readonly IPlatformGuard _guard;

    /// <summary>按当前运行平台构造（路由表 <see cref="PlatformGuardRouter.Current"/>）。</summary>
    public PlatformGuardNode() : this(PlatformGuardRouter.Current) { }

    /// <summary>注入指定平台护栏（测试或跨平台诊断用）。</summary>
    /// <param name="guard">平台护栏实现。</param>
    public PlatformGuardNode(IPlatformGuard guard) =>
        _guard = guard ?? throw new ArgumentNullException(nameof(guard));

    /// <summary>当前 node 绑定的平台。</summary>
    public PlatformOs Platform => _guard.Kind;

    /// <summary>评估一条完整命令文本；命中返回判定结果，放行返回 null。</summary>
    /// <param name="context">评估上下文。</param>
    /// <returns>命中结果；放行返回 null。</returns>
    public PlatformGuardFinding? Evaluate(PlatformGuardContext context) => _guard.Evaluate(context);

    /// <summary>评估单个文件路径（写入/删除目标）；命中返回判定结果，放行返回 null。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>命中结果；放行返回 null。</returns>
    public PlatformGuardFinding? EvaluatePath(string path) => _guard.EvaluatePath(path);
}
