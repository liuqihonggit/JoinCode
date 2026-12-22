namespace JoinCode.Abstractions.Models.Goal;

/// <summary>目标执行模式</summary>
public enum GoalMode {
    /// <summary>单目标直接轮询循环</summary>
    [EnumValue("single")] Single,
    /// <summary>多子目标 DAG 蜂群循环</summary>
    [EnumValue("swarm")] Swarm
}