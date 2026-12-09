namespace Core.Utils;

/// <summary>
/// Actor 生命周期接口 — 提供释放状态查询(Akka 对齐)。
/// <para>ActorBase 实现此接口,GracefulStop 等工具通过此接口查询 Actor 是否已终止。</para>
/// </summary>
public interface IActorLifecycle : IAsyncDisposable {
    /// <summary>Actor 是否已释放(DisposeAsync 已完成)</summary>
    bool IsDisposed { get; }
}
