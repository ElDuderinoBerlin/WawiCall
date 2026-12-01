using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

public sealed record PartyProject(string? Number, string? Name, DateOnly? StartedOn, DateOnly? EndedOn, bool? Completed);

public interface IPartyProjectSource
{
    Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token);
}
