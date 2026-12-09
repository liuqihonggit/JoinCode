namespace Core.Scheduling.Tasks;

internal sealed record UnregisterTeammateCmd(string TeammateId) : ITeammateCommand;
