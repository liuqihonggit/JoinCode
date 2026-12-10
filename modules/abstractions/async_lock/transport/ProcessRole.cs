namespace Core.Utils;

/// <summary>
/// 进程角色 — 主机/从机。
/// </summary>
public enum ProcessRole {
    /// <summary>主机 — 传输层服务器，接收所有从机连接，转发消息。</summary>
    [EnumValue("host")] Host,

    /// <summary>从机 — 传输层客户端，连接主机，通过主机转发消息。</summary>
    [EnumValue("slave")] Slave,
}
