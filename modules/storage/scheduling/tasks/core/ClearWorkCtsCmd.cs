namespace Core.Scheduling.Tasks;

internal sealed record ClearWorkCtsCmd(TeammateId TeammateId) : ITeammateCommand;
