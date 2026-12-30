namespace JoinCode.Hands.Scenarios;

[Scenario("environment", "环境感知与撤销场景：获取环境状态、等待空闲、撤销操作、查历史。",
    Tools = new[] { "get_environment_state", "wait_for_idle", "undo_last_action", "get_operation_history" },
    SuggestedFlow = "get_environment_state → (操作) → undo_last_action / get_operation_history",
    Tips = "操作前 get_environment_state 确认环境，出错用 undo_last_action 回退，get_operation_history 查过往。")]
internal static class EnvironmentScenarioRegistration { }