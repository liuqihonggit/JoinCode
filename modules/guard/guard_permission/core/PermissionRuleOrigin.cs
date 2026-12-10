namespace Core.Configuration;

/// <summary>
/// 工具权限规则来源 — 决定 settings.json 热加载时的保留/重建策略。
/// </summary>
public enum PermissionRuleOrigin {
    /// <summary>未知/基线来源（内置默认、CLI 参数、测试注入）— 热加载必须保留。</summary>
    Unknown = 0,

    /// <summary>settings.json 来源 — 热加载时整体重建，删除即撤回。</summary>
    Settings = 1,

    /// <summary>运行时永久批准 — settings.json 是唯一持久化源；热加载时先移除，再由 settings 重建。</summary>
    Runtime = 2,
}
