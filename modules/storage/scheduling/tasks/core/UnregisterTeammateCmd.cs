namespace Core.Scheduling.Tasks;

internal sealed record UnregisterTeammateCmd(TeammateId TeammateId) : ITeammateCommand;
