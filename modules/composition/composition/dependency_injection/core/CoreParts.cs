namespace Core.DependencyInjection;

/// <summary>
/// 核心服务装配的工厂零件（ADR 0183）——装配由 services/*.yaml 声明，这里只负责「怎么造」。
/// </summary>
public static class CoreParts {
    /// <summary>
    /// 把 <see cref="IOptions{TOptions}"/> 里的 <see cref="FileOperationConfig"/> 摊平成服务实例。
    /// <para>消费者直接注入配置对象，避免各自展开 <see cref="IOptions{TOptions}"/>。</para>
    /// </summary>
    /// <param name="options">已绑定的配置。</param>
    /// <returns>文件操作配置。</returns>
    public static FileOperationConfig CreateFileOperationConfig(IOptions<FileOperationConfig> options) =>
        options.Value;

    /// <summary>
    /// 构造 <see cref="ShellExecutionConfig"/> 并应用环境变量覆盖
    /// （<c>JCC_ABSOLUTE_TIMEOUT_SECONDS</c> / <c>JCC_RESUME_TIMEOUT_SECONDS</c>）。
    /// <para>覆盖逻辑是纯计算 <see cref="ServiceRegistrationConfigValidator.ApplyEnvOverrides"/>，装配代码只负责喂环境变量。</para>
    /// </summary>
    /// <param name="options">已绑定的配置。</param>
    /// <returns>应用覆盖后的配置。</returns>
    public static ShellExecutionConfig CreateShellExecutionConfig(IOptions<ShellExecutionConfig> options) =>
        ServiceRegistrationConfigValidator.ApplyEnvOverrides(
            options.Value,
            Environment.GetEnvironmentVariable(JccEnvVar.AbsoluteTimeoutSeconds.ToValue()),
            Environment.GetEnvironmentVariable(JccEnvVar.ResumeTimeoutSeconds.ToValue()));
}
