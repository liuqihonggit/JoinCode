namespace JoinCode.ChatCommands;

/// <summary>
/// 澄清输出模板（TASK368）— 共享澄清模块的两种收尾格式：公共澄清契约相同，只是完成时输出的东西不同。
/// </summary>
public enum ClarificationTemplate {
    /// <summary><c>/ask</c>（<c>/??</c>）需求澄清模板 — 用户确认后输出 <see cref="ClarificationContract.DoneMarker"/> 标记 + 需求清单。</summary>
    Ask,

    /// <summary><c>/goal</c> 目标澄清模板 — 逐个询问 GoalSpec 6 字段，用户确认后输出 GoalSpec JSON 进入自主循环。</summary>
    GoalSpec,
}