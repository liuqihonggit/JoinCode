namespace JoinCode.Hands.Scenarios;

[Scenario("observation", "观察学习场景：录制操作、抽象模式、优化步骤、从逻辑复现。",
    Tools = new[] { "start_observation", "learn_from_observation", "optimize_steps", "reproduce_from_logic" },
    SuggestedFlow = "start_observation → learn_from_observation → optimize_steps → reproduce_from_logic",
    Tips = "先 start_observation 录制操作序列，learn_from_observation 提取模式，optimize_steps 优化后 reproduce_from_logic 复现。")]
internal static class ObservationScenarioRegistration { }