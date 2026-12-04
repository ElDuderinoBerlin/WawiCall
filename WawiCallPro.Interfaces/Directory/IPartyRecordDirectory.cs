using System.Collections.Immutable;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Reads the owner and related contacts in the explicitly selected company.</summary>
public interface IPartyRecordDirectory : IBusinessDirectory
{
    Task<ImmutableArray<Party>> GetRelatedPartiesAsync(PartyKey owner, CancellationToken cancellationToken);
}

public interface IPartyDocumentSource
{
    Task<PartyBusinessList<PartyDocument>> GetDocumentsAsync(PartyKey owner, string? partyNumber, CancellationToken cancellationToken);
}

public sealed record PartyDocument(string? Name, string? Description, string? Reference, DateTime? Date);
