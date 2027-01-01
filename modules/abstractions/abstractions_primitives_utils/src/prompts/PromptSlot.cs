namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 提示词槽位（ADR 0270）— 事件型注入点的稳定位置标识。
/// <para>提示词片段 yml 在 <c>slots:</c> 中声明自己归属的槽，运行时由
/// <see cref="PromptResourceCatalog.RenderSlot"/> 按槽自动装配；
/// 消费点只认枚举，不认片段名、不拼文案。</para>
/// </summary>
public enum PromptSlot {
    /// <summary>长任务泵：每小时目标复核。</summary>
    [EnumValue("long_task_pump")]
    LongTaskPump,

    /// <summary>Goal 停滞告警：目标长时间低产出时注入的提醒。</summary>
    [EnumValue("goal_stagnation_alert")]
    GoalStagnationAlert,
}
