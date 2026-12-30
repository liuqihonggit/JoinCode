namespace JoinCode.Hands.Scenarios;

[Scenario("desktop", "桌面操作场景：通过四叉树夹逼法定位屏幕元素并点击/输入/拖拽。看不清就反复 zoom，每次选 1/2/3/4 缩小到目标所在象限。",
    Tools = new[] { "desktop_look", "desktop_zoom", "desktop_detect", "desktop_click", "desktop_type", "desktop_drag" },
    SuggestedFlow = "look → zoom(重复直到看清) → detect → click",
    Tips = "看不清就反复 zoom，每次选 1/2/3/4 缩小到目标所在象限。点错了调 desktop_scene_status 看历史再 zoom back。")]
internal static class DesktopScenarioRegistration { }