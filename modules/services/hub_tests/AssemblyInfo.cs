// Hub 测试都会启动真实 HttpListener/TcpListener（Hub HTTP 端口 + 端口+1 的 TCP 通道），
// 并行跑两个测试类会互相抢端口（GetFreePort 只保证单次分配唯一）。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
