namespace JoinCode.Abstractions.Tools;

/// <summary>内嵌策略及其原始 YAML 的 SHA-256（信任目录比对用）。</summary>
internal sealed record LoadedCliToolPolicy(CliToolPolicyManifest Manifest, Sha256Hex Sha256Hex);
