namespace JoinCode.Abstractions.Tools;

/// <summary>从目标 exe 的 PE manifest resource 只读提取内嵌 policy.yaml。</summary>
internal static class CliToolPolicyResourceReader {
    private const string PolicyResourceMarker = ".policy.";

    /// <summary>
    /// 判断镜像是否嵌入了策略资源 — 迁移期按此决定强制鉴权还是保持旧行为。
    /// <para>只匹配资源名不解析 YAML：资源存在但内容损坏时仍交给 broker 报 <c>Policy.Load</c>，保持 fail-closed。</para>
    /// </summary>
    /// <param name="path">目标镜像路径。</param>
    /// <returns>存在策略资源则 true。</returns>
    public static bool HasEmbeddedPolicy(string path) {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        using var peReader = new System.Reflection.PortableExecutable.PEReader(stream);
        if (!peReader.HasMetadata) return false;

        var metadata = peReader.GetMetadataReader();
        foreach (var handle in metadata.ManifestResources) {
            var name = metadata.GetString(metadata.GetManifestResource(handle).Name);
            if (name.EndsWith(".yaml", StringComparison.Ordinal)
                && name.IndexOf(PolicyResourceMarker, StringComparison.Ordinal) >= 0) {
                return true;
            }
        }
        return false;
    }

    public static CliToolPolicyManifest LoadFromExecutable(string path, string? expectedExecutableName = null) =>
        LoadWithHashFromExecutable(path, expectedExecutableName).Manifest;

    /// <param name="path">目标镜像路径。</param>
    /// <param name="expectedExecutableName">期望的策略 executables 成员；为空则不校验。</param>
    /// <param name="expectedPolicyId">期望的 policy_id；jcc 同时内嵌 slash/base 策略时必须指定。</param>
    public static LoadedCliToolPolicy LoadWithHashFromExecutable(
        string path,
        string? expectedExecutableName = null,
        string? expectedPolicyId = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        using var peReader = new System.Reflection.PortableExecutable.PEReader(stream);
        if (!peReader.HasMetadata) {
            throw new InvalidOperationException($"'{path}' 不包含 .NET 元数据，无法读取内嵌权限策略");
        }

        var metadata = peReader.GetMetadataReader();
        var resourcesRva = peReader.PEHeaders.CorHeader?.ResourcesDirectory.RelativeVirtualAddress ?? 0;
        if (resourcesRva == 0) {
            throw new InvalidOperationException($"可执行文件 '{path}' 没有 CLI 资源目录");
        }

        LoadedCliToolPolicy? firstPolicy = null;
        foreach (var handle in metadata.ManifestResources) {
            var resource = metadata.GetManifestResource(handle);
            var name = metadata.GetString(resource.Name);
            if (!name.EndsWith(".yaml", StringComparison.Ordinal)
                || name.IndexOf(PolicyResourceMarker, StringComparison.Ordinal) < 0) continue;

            var block = peReader.GetSectionData(resourcesRva + (int)resource.Offset);
            var reader = block.GetReader();
            if (reader.Length < sizeof(int)) {
                throw new InvalidOperationException($"策略资源 '{name}' 长度头越界");
            }
            var size = reader.ReadInt32();
            if (size < 0 || size > reader.RemainingBytes) {
                throw new InvalidOperationException($"策略资源 '{name}' 长度越界");
            }
            var bytes = reader.ReadBytes(size);
            var policy = CliToolPolicyLoader.Parse(Encoding.UTF8.GetString(bytes), $"{path}!{name}");
            if (expectedPolicyId is not null
                && !string.Equals(policy.PolicyId, expectedPolicyId, StringComparison.Ordinal)) {
                continue;
            }
            var loaded = new LoadedCliToolPolicy(policy, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
            firstPolicy ??= loaded;
            if (string.IsNullOrWhiteSpace(expectedExecutableName)
                || policy.Executables.Any(candidate =>
                    string.Equals(candidate, expectedExecutableName, StringComparison.OrdinalIgnoreCase))) {
                return loaded;
            }
        }

        if (firstPolicy is not null) {
            throw new InvalidOperationException(
                $"可执行文件 '{path}' 的内嵌策略均不适用于 '{expectedExecutableName}'；检查 policy.yaml 的 executables 字段");
        }
        if (expectedPolicyId is not null) {
            throw new InvalidOperationException(
                $"可执行文件 '{path}' 未嵌入 policy_id='{expectedPolicyId}' 的策略资源");
        }
        throw new InvalidOperationException($"可执行文件 '{path}' 未嵌入 '*{PolicyResourceMarker}*.yaml' 权限策略");
    }
}
