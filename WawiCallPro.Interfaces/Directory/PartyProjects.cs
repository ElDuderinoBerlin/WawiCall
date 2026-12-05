using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

public sealed record PartyProject(string? Number, string? Name, DateOnly? StartedOn, DateOnly? EndedOn, bool? Completed)
{
    public string? Description { get; init; }
}

public interface IPartyProjectSource
{
    Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token);
}
