namespace JoinCode.Reasoning.DependencyInjection;


/// <summary>
/// 推理引擎DI注册
/// </summary>
public static class ReasoningServiceExtensions {
    /// <summary>
    /// 注册推理引擎（吃熊猫罪预设）
    /// </summary>
    public static IServiceCollection AddReasoning(this IServiceCollection services, ReasoningOptions? options = null) {
        var opts = options ?? ReasoningOptions.Panda;
        services.AddSingleton(opts);
        // 引擎/取证/权重服务由 services/llm.yaml 清单注册（含三种 ReasoningAgent 的注册优先级顺序）

        return services;
    }

    /// <summary>
    /// 注册推理引擎（指定预设）
    /// </summary>
    public static IServiceCollection AddReasoning(this IServiceCollection services, ReasoningPreset preset) {
        return services.AddReasoning(ReasoningOptions.FromPreset(preset));
    }
}