namespace Hub.Tests;

/// <summary>
/// Hub 测试集合 — 两类测试都会启动真实 HttpListener/TcpListener（Hub HTTP 端口 + 端口+1 的 TCP 通道），
/// 同一集合内串行执行，避免并行时端口互相占用（HTTP.sys 先占住端口后 TcpListener 绑定会 WSAEACCES）。
/// </summary>
[CollectionDefinition("HubServer")]
public sealed class HubServerCollection;
