namespace JoinCode.Hands.Scenarios;

[Scenario("macro", "宏录制场景：录制操作序列并回放，自动化重复任务。",
    Tools = new[] { "start_recording", "stop_recording", "play_macro", "list_macros" },
    SuggestedFlow = "start_recording → (执行操作) → stop_recording → play_macro",
    Tips = "录制时正常操作，stop_recording 保存序列。play_macro 回放，list_macros 查看已存宏。")]
internal static class MacroScenarioRegistration { }