namespace Core.Utils;

/// <summary>
/// 传输拓扑类型 — 邮箱跨进程通信的网络结构。
/// </summary>
public enum TransportTopology {
    /// <summary>星型拓扑 — 主机中心转发，从机连主机。先实现。</summary>
    [EnumValue("star")] Star,

    /// <summary>网状拓扑 — 每进程一个管道，点对点直连。后续。</summary>
    [EnumValue("mesh")] Mesh,

    /// <summary>总线拓扑 — 共享服务器，多客户端连同一管道。后续。</summary>
    [EnumValue("bus")] Bus,
}
