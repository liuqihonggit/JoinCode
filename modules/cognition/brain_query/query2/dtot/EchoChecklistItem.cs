namespace Core.Query.DToT;

/// <summary>逐条打勾清单项。</summary>
internal sealed record EchoChecklistItem(
    string CheckName,
    string Verdict,
    EvidenceRecord[] Evidence,
    bool Passed);
