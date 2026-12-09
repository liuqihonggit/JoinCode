namespace Core.Query.DToT;

/// <summary>整机确定性预算。</summary>
internal sealed record DToTBudget(int TotalMs, int MaxLlmCalls, int MaxTurnsAtS3);
