namespace JoinCode.Gui.WebHost;

/// <summary>消息反馈问题分类（DSH 契约词汇）</summary>
internal enum DshFeedbackCategory {
    /// <summary>其他</summary>
    [EnumValue("other")]
    Other,
    /// <summary>任务结果</summary>
    [EnumValue("task-result")]
    TaskResult,
    /// <summary>指令遵循</summary>
    [EnumValue("instruction-following")]
    InstructionFollowing,
    /// <summary>产品交互</summary>
    [EnumValue("product-interaction")]
    ProductInteraction,
    /// <summary>服务稳定性</summary>
    [EnumValue("service-stability")]
    ServiceStability,
    /// <summary>资源消耗</summary>
    [EnumValue("resource-cost")]
    ResourceCost,
    /// <summary>安全隐私权限</summary>
    [EnumValue("security-privacy-permission")]
    SecurityPrivacyPermission,
}
