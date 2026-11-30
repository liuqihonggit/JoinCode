using JoinCode.Abstractions.LLM;

namespace JoinCode.Abstractions.Configuration.Providers;

/// <summary>
/// 努力级别的读写通道（TASK151 §8.3）— 让配置层在不引用 <c>IExecutionSettingsProvider</c> 的前提下
/// 把「新模型不支持 max」落到请求侧。
/// <para>为什么需要这一层：<c>IExecutionSettingsProvider</c> 在 Abstractions.AI，guard 不引用它；
/// 而 effort 的写入必须与 <c>/effort</c> 命令写**同一个对象**，否则「降级」只改了个没人读的副本
/// （TASK150 里「改拷贝」已经踩过三次）。</para>
/// <para>实现方在装配层，通常直接转发给 <c>IExecutionSettingsProvider</c>，不自己存值。</para>
/// </summary>
public interface IEffortLevelSetting {
    /// <summary>当前会话内生效的努力级别。</summary>
    EffortLevel Current { get; }

    /// <summary>
    /// 写回努力级别 — 会话内生效，不持久化（持久化是 <c>/effort</c> 命令的职责，
    /// 切换供应商属于临时性降级，不该改用户存下来的偏好）。
    /// </summary>
    /// <param name="level">目标级别。</param>
    void Set(EffortLevel level);
}
