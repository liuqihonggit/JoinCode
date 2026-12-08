namespace JoinCode.Rg;

internal sealed record RgOptions(
    RgSearchSpec Search,
    RgOutputSpec Output,
    bool StdinPathInferred = false);
