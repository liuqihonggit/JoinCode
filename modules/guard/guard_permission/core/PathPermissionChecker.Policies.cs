namespace Core.Permission;

public sealed partial class PathPermissionChecker {
    private PathPermissionCheckResult ExecuteReadChain(string normalizedPath, string path) {
        var data = PathPermissionPolicyData.Default;
        var trace = new List<string>(data.ReadChain.Count);
        foreach (var policyId in data.ReadChain) {
            trace.Add(policyId);
            var result = EvaluateReadPolicy(policyId, normalizedPath, path);
            if (result is not null) return result.WithPolicy(policyId, trace);
        }
        return PathPermissionCheckResult.Ask($"读取路径 {path} 在允许的工作目录之外，需要用户确认。")
            .WithPolicy("default-ask", trace);
    }

    private PathPermissionCheckResult ExecuteWriteChain(string normalizedPath) {
        var data = PathPermissionPolicyData.Default;
        var trace = new List<string>(data.WriteChain.Count);
        foreach (var policyId in data.WriteChain) {
            trace.Add(policyId);
            var result = EvaluateWritePolicy(policyId, normalizedPath);
            if (result is not null) return result.WithPolicy(policyId, trace);
        }
        return PathPermissionCheckResult.Ask("写入路径在允许的工作目录之外，需要用户确认。")
            .WithPolicy("default-ask", trace);
    }

    private PathPermissionCheckResult? EvaluateReadPolicy(string policyId, string normalizedPath, string path) => policyId switch {
        "unc-path" => IsUncPath(normalizedPath)
            ? PathPermissionCheckResult.Ask($"读取路径 {path} 是 UNC 路径，可能访问网络资源，需要手动批准。") : null,
        "suspicious-windows-path" => SecurityPatterns.HasSuspiciousWindowsPathPattern(normalizedPath)
            ? PathPermissionCheckResult.Ask($"读取路径 {path} 包含可疑的 Windows 路径模式，需要手动验证。") : null,
        "read-deny-override" => DenyOrAsk(MatchRule(normalizedPath, PathPermissionToolType.Read, PermissionBehavior.Deny),
            $"读取 {path} 的权限已被拒绝。", PermissionBehavior.Deny),
        "read-ask-override" => DenyOrAsk(MatchRule(normalizedPath, PathPermissionToolType.Read, PermissionBehavior.Ask),
            $"读取路径 {path} 需要用户确认。", PermissionBehavior.Ask),
        "write-implies-read" => CheckWritePermissionInternal(normalizedPath).Decision == PermissionBehavior.Allow
            ? PathPermissionCheckResult.Allow("编辑权限隐含读取权限") : null,
        "working-directory" => IsInWorkingDirectory(normalizedPath)
            ? PathPermissionCheckResult.Allow("路径在工作目录内") : null,
        "internal-readable-dirs" => CheckInternalReadablePath(normalizedPath),
        "read-allow-rule" => MatchRule(normalizedPath, PathPermissionToolType.Read, PermissionBehavior.Allow) is { } rule
            ? PathPermissionCheckResult.Allow($"匹配允许规则: {rule.Pattern}", rule) : null,
        "external-path-existence" => CheckExternalPathExistence(normalizedPath, path),
        "default-ask" => PathPermissionCheckResult.Ask($"读取路径 {path} 在允许的工作目录之外，需要用户确认。"),
        _ => PathPermissionCheckResult.Ask($"读取路径 {path} 的策略 '{policyId}' 未注册，安全默认需要确认。"),
    };

    private PathPermissionCheckResult? EvaluateWritePolicy(string policyId, string normalizedPath) => policyId switch {
        "unc-path" => IsUncPath(normalizedPath)
            ? PathPermissionCheckResult.Ask("写入路径是 UNC 路径，可能访问网络资源，需要手动批准。") : null,
        "suspicious-windows-path" => SecurityPatterns.HasSuspiciousWindowsPathPattern(normalizedPath)
            ? PathPermissionCheckResult.Ask("写入路径包含可疑的 Windows 路径模式，需要手动验证。") : null,
        "edit-deny-override" => DenyOrAsk(MatchRule(normalizedPath, PathPermissionToolType.Edit, PermissionBehavior.Deny),
            "写入权限已被拒绝。", PermissionBehavior.Deny),
        "edit-ask-override" => DenyOrAsk(MatchRule(normalizedPath, PathPermissionToolType.Edit, PermissionBehavior.Ask),
            "写入路径需要用户确认。", PermissionBehavior.Ask),
        "working-directory" => IsInWorkingDirectory(normalizedPath)
            ? PathPermissionCheckResult.Allow("路径在工作目录内") : null,
        "edit-allow-rule" => MatchRule(normalizedPath, PathPermissionToolType.Edit, PermissionBehavior.Allow) is { } rule
            ? PathPermissionCheckResult.Allow($"匹配允许规则: {rule.Pattern}", rule) : null,
        "default-ask" => PathPermissionCheckResult.Ask("写入路径在允许的工作目录之外，需要用户确认。"),
        _ => PathPermissionCheckResult.Ask($"写入路径的策略 '{policyId}' 未注册，安全默认需要确认。"),
    };

    private static PathPermissionCheckResult? DenyOrAsk(PathPermissionRule? rule, string reason, PermissionBehavior behavior) {
        if (rule is null) return null;
        return behavior == PermissionBehavior.Deny
            ? PathPermissionCheckResult.Deny(reason, rule)
            : PathPermissionCheckResult.Ask(reason, rule);
    }
}