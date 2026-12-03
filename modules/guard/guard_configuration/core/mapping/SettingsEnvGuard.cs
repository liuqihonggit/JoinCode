namespace Core.Configuration;

/// <summary>
/// settings.json env 键危险黑名单 — 对齐 TS managedEnv 危险变量防线。
/// <para>拦截四类攻击面：① 进程基础设施劫持（PATH 改命令解析/USERPROFILE 改路径根基）
/// ② 动态库注入（LD_PRELOAD/DYLD_* 加载任意代码）③ TLS 校验关闭（NODE_TLS_REJECT_UNAUTHORIZED/
/// CA 证书覆盖 → 中间人）④ 流量劫持（HTTP(S)_PROXY 改全部出网路径）。</para>
/// <para>大小写不敏感（Windows 环境变量不区分大小写）。拒绝时记录四要素日志：
/// 为什么拒绝/什么键/哪层拦截/正确做法（用户级环境变量或供应商专属变量）。</para>
/// </summary>
public static class SettingsEnvGuard {
    /// <summary>
    /// 危险键集合 — 数据来自 <c>resources/guard/settings_env_guard.yml</c>（<see cref="SettingsEnvGuardData"/>）。
    /// </summary>
    private static FrozenSet<string> DangerousKeys => SettingsEnvGuardData.Default.DangerousKeys;

    /// <summary>
    /// 判定 env 键是否危险（黑名单命中）。
    /// </summary>
    /// <param name="key">环境变量名。</param>
    /// <returns>true 表示危险键，注入层必须拒绝。</returns>
    public static bool IsDangerous(string key) => DangerousKeys.Contains(key);
}
