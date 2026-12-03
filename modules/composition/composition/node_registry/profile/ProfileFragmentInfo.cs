namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// profile 分片描述（诊断用）—— <c>--dump-nodes --json</c> 的 <c>fragments</c> 段数据源。
/// </summary>
/// <param name="Profile">所属 profile 名。</param>
/// <param name="File">分片相对路径（如 <c>base/chat.yaml</c>）。</param>
/// <param name="Consumers">分片内声明的消费点数量。</param>
public sealed record ProfileFragmentInfo(string Profile, string File, int Consumers);
