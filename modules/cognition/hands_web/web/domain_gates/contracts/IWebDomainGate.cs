namespace Services.Web;

/// <summary>
/// 网页域名安全门闸接口 — 在本地抓取管道执行前判断目标域名是否允许访问。
/// 供应商门闸实现继承 <see cref="WebDomainGateBase"/>，按优先级组成门闸链；不可用/失败不阻塞抓取（fail-open）。
/// </summary>
public interface IWebDomainGate {
    /// <summary>
    /// 门闸名称（用于日志与诊断）。
    /// </summary>
    string Name { get; }

    /// <summary>
    /// 执行优先级，数值越小越先执行。
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// 当前门闸是否可用（所需配置/凭据就绪）。
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// 检查域名是否允许抓取。
    /// </summary>
    /// <param name="domain">待检查的域名。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>域名检查结果（Allowed/Blocked/CheckFailed）。</returns>
    Task<DomainCheckResult> CheckAsync(string domain, CancellationToken cancellationToken = default);
}