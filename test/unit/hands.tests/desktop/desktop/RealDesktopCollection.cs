namespace JoinCode.Hands.Desktop.Tests;

/// <summary>
/// 真实桌面测试串行集合 — 环境变量（CI/GITHUB_ACTIONS）与真实截屏为进程级共享资源，
/// 并行执行时会互相污染（TASK343）。
/// </summary>
[CollectionDefinition("RealDesktop", DisableParallelization = true)]
public sealed class RealDesktopCollection;
