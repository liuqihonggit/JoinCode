namespace NativeTui.Core;

/// <summary>
/// TASK427 — TUI 全局降低动态（Reduced Motion）门面：集中提供闪烁相位 / 帧相位时间等动效判定，
/// 各消费点经此门面接入，避免在渲染器内散落开关分支。
/// <para>读取属性（非缓存静态字段），运行期环境变量覆盖可即时切换；默认 0（现状回退）时
/// 各方法逐字节保持既有行为，开关 1 时静态化方波闪烁与帧相位。</para>
/// </summary>
public static class TuiMotion
{
    /// <summary>是否降低动态（TuiParams `Motion.ReducedMotion=1`；0/缺省 = 现状回退）。
    /// 实时读取 TuiParams，不缓存字段，便于测试环境变量切换。</summary>
    public static bool ReducedMotionEnabled => TuiParams.GetInt("Motion.ReducedMotion") == 1;

    /// <summary>
    /// TASK428 — 是否应播放帧动画：降低动态时 false（静止首帧/静态色/无位移闪烁）；
    /// 现状回退 true。实时读取 TuiParams，不缓存字段，便于测试环境变量切换。
    /// </summary>
    public static bool ShouldAnimate => !ReducedMotionEnabled;

    /// <summary>
    /// TASK427 — 方波闪烁相位判定：降低动态时恒亮（不进入熄灭半周期）；现状按
    /// `animTimeMs / intervalMs % 2 == 0` 判亮（与既有 600ms 方波口径一致）。
    /// intervalMs &lt;= 0 防除零（按恒亮处理，避免非法间隔把状态圆点吞掉）。
    /// </summary>
    /// <param name="animTimeMs">动画时钟累计毫秒。</param>
    /// <param name="intervalMs">方波半周期毫秒（>0 有效）。</param>
    /// <returns>true = 亮相位（显示 ●）；false = 灭相位（空格）。</returns>
    public static bool BlinkOn(long animTimeMs, int intervalMs)
    {
        if (ReducedMotionEnabled)
        {
            return true;
        }

        if (intervalMs <= 0)
        {
            return true;
        }

        return animTimeMs / intervalMs % 2 == 0;
    }

    /// <summary>
    /// TASK427 — 动画帧相位时间：降低动态时归零（静止在首帧）；现状原样透传。
    /// </summary>
    /// <param name="animTimeMs">动画时钟累计毫秒。</param>
    /// <returns>参与帧序号计算的相位时间。</returns>
    public static long PhaseTime(long animTimeMs) => ReducedMotionEnabled ? 0 : animTimeMs;
}
