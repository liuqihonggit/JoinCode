namespace Hub.Tests;

/// <summary>
/// 测试端口分配 — AgentHubServer 固定占用 port（HTTP）和 port+1（TCP 消息通道），
/// 只探测 port 会随机落进 Windows 保留端口段，导致 TcpListener 绑定 port+1 时 WSAEACCES。
/// </summary>
internal static class HubTestPorts {
    internal static int GetHubPort() {
        for (var attempt = 0; attempt < 50; attempt++) {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            if (CanBind(port) && CanBind(port + 1))
                return port;
        }
        throw new InvalidOperationException("找不到同时可绑定 port 与 port+1 的测试端口");
    }

    private static bool CanBind(int port) {
        try {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        } catch (SocketException) {
            return false;
        }
    }
}
