namespace Core.Scheduling.Tasks;

internal sealed record ClearWorkCtsCmd(string TeammateId) : ITeammateCommand;
