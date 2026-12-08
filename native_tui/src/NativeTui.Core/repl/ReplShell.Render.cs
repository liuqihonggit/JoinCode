namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 渲染与上屏（partial；行为已迁入 RenderController）。</summary>
public sealed partial class ReplShell
{
    private readonly RenderController _render;

    internal void RenderAndFlush() => _render.RenderAndFlush();
    internal void AdvanceAnimClock() => _render.AdvanceAnimClock();
    internal void EnsureScreens() => _render.EnsureScreens();
    public void WriteExit() => _render.WriteExit();

    /// <summary>动画相位时钟（A7 测试断言面 — 失焦冻结/恢复推进验证）。</summary>
    internal long AnimTimeMsInternal => _renderState.AnimTimeMs;

    /// <summary>后缓冲（resize 测试断言面 — 屏尺寸/重建复用判定）。</summary>
    internal Screen? BackBuffer => _screenBuffers.Back;

    /// <summary>前缓冲（渲染完成帧 — 测试断言面：RenderAndFlush 写入 _screenBuffers.Back 后交换至此）。</summary>
    internal Screen? FrontBuffer => _screenBuffers.Front;

    /// <summary>resize 跨尺寸 diff 旧帧（测试断言面 — 重建时保留旧屏供 InlineComposer append/fullReset）。</summary>
    internal Screen? PrevOverride => _screenBuffers.PrevOverride;

    /// <summary>渲染与上屏行为 — 从 ReplShell 迁出的独立控制器（持有宿主引用访问共享状态）。</summary>
}
