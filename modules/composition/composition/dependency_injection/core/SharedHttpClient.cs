namespace Core.DependencyInjection;

/// <summary>
/// 共享 HttpClient 实例 — 桥接 由清单声明驱动注册与原始实例注册
/// <para>多个服务（RemoteAgentTaskExecutor 等）依赖 HttpClient</para>
/// </summary>
public sealed partial class SharedHttpClient : System.Net.Http.HttpClient;