namespace Core.Security.Platform;

/// <summary>
/// Unix 系平台护栏中间基类 — 收敛 macOS 与 Linux 共用的 POSIX 路径语义
/// （<c>/</c> 分隔、词法折叠 <c>~</c>/<c>$HOME</c>、根 <c>/</c> 与 <c>/*</c>），
/// 子类只声明平台枚举与构造（ADR 0239 继承树：PlatformGuardBase → UnixPlatformGuardBase → MacOs/Linux）。
/// </summary>
public abstract class UnixPlatformGuardBase : PlatformGuardBase {
    /// <summary>构造 Unix 系平台护栏。</summary>
    /// <param name="rules">平台护栏规则集。</param>
    protected UnixPlatformGuardBase(PlatformGuardRules rules) : base(rules) { }

    /// <inheritdoc />
    protected override char PathSeparator => '/';

    /// <inheritdoc />
    protected override string NormalizePath(string path, string workingDirectory)
        => NormalizeUnixPath(path, workingDirectory);

    /// <inheritdoc />
    protected override bool IsRootOrWildcardRoot(string normalizedPath)
        => normalizedPath is "/" or "/*";
}
