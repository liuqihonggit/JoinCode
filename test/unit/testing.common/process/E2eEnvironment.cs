namespace Testing.Common.Process;

/// <summary>
/// E2E 测试共享的环境变量约定 — 让"为什么要设这些变量"只说一次。
/// <para>
/// <see cref="AllowDirectFallback"/>：E2E 目标是进程内引擎会话或直连 MockServer 的 jcc.exe，
/// 都不该走 ADR 0155 的 Hub 协议。EngineApplicationBuilder 会先探测本机 jcchub.exe
/// （localhost:3457）—— 探活命中就优先走 Hub，忽略 JCC_VENDOR/JCC_ENDPOINT，断言全失败；
/// 探活失败则抛"Hub 服务不可达"直接终止（进程内会话连回退都没有）。
/// CI 在 workflow 顶层设了这个变量才掩盖了依赖，本机没设就必挂。
/// 所有 E2E 环境构造点统一设它：进程内用 EnvVarScope，子进程用 JccEnvBuilder。
/// </para>
/// </summary>
public static class E2eEnvironment {
    /// <summary>E2E 强制直连回退的环境变量名（见类注释：绕过 Hub 探测）。</summary>
    public const string AllowDirectFallbackKey = "JCC_ALLOW_DIRECT_FALLBACK";

    /// <summary>开启直连回退的值。</summary>
    public const string AllowDirectFallbackValue = "1";
}
