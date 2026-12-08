namespace IO.ProcessService;

public sealed partial class GitHubApiClient {
    private string ResolveToken() {
        var token = Environment.GetEnvironmentVariable(JccEnvVar.GithubToken.ToValue())
            ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        if (string.IsNullOrWhiteSpace(token)) {
            // Fallback: 从 gh CLI 存储位置读取 token(不调 gh 进程)
            token = (_ghTokenResolver ?? TryGetGhConfigToken)();
        }
        if (string.IsNullOrWhiteSpace(token)) {
            throw ConfigurationException.Missing("JCC_GITHUB_TOKEN (或 GITHUB_TOKEN)");
        }
        return token;
    }

    /// <summary>
    /// 从 gh CLI 存储位置读取 token — Windows: Credential Manager, Linux/Mac: hosts.yml
    /// <para>不调 gh 进程,直接读取存储位置,卸载 gh CLI 后仍可用</para>
    /// </summary>
    private string? TryGetGhConfigToken() {
        if (OperatingSystem.IsWindows())
            return TryGetGhTokenFromCredentialManager();
        return TryGetGhTokenFromHostsYml();
    }

    /// <summary>
    /// 从 Windows Credential Manager 读取 gh CLI token — target: gh:github.com:
    /// <para>P/Invoke CredRead,AOT 兼容(原生调用非反射)</para>
    /// </summary>
    private static string? TryGetGhTokenFromCredentialManager() {
        try {
            return ReadCredential("gh:github.com:");
        } catch {
            return null;
        }
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredRead(string target, uint type, int reserved, out IntPtr credential);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr cred);

    /// <summary>
    /// 读取 Windows Credential Manager 中的 generic credential — 返回 UTF-8 解码的 blob
    /// </summary>
    private static string? ReadCredential(string target) {
        if (!CredRead(target, 1, 0, out var credPtr)) return null;
        try {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
            if (cred.CredentialBlobSize == 0) return null;
            var blobBytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, blobBytes, 0, (int)cred.CredentialBlobSize);
            return Encoding.UTF8.GetString(blobBytes);
        } finally {
            CredFree(credPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    /// <summary>
    /// 从 gh CLI hosts.yml 读取 oauth_token — Linux/Mac: ~/.config/gh/hosts.yml
    /// </summary>
    private string? TryGetGhTokenFromHostsYml() {
        try {
            var configDir = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? _fs.CombinePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            var hostsPath = _fs.CombinePath(configDir, "gh", "hosts.yml");
            if (!_fs.FileExists(hostsPath)) return null;
            foreach (var line in _fs.ReadAllLines(hostsPath)) {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("oauth_token:", StringComparison.OrdinalIgnoreCase))
                    return trimmed[12..].Trim();
            }
            return null;
        } catch {
            return null;
        }
    }
}
