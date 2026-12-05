using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

internal sealed class ProPartyProjects(IProApiSession session, ProPartyDirectory parties, IPartyPurchaseSource purchases) : IPartyProjectSource
{
    public async Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        if (party.Kind == PartyKind.Customer)
        {
            var customer = await parties.GetPartyAsync(party, token).ConfigureAwait(false);
            if (customer?.Key != party || string.IsNullOrWhiteSpace(customer.Number))
                return new([], "Für diesen Kunden fehlt eine eindeutige Kundennummer zur Projektzuordnung.") { IsComplete = false };
            var rows = await ReadAsync(party, "customerNumber: { eq: " + JsonSerializer.Serialize(customer.Number) + " }", token)
                .ConfigureAwait(false);
            if (rows.Any(row => row.CustomerNumber != customer.Number)) throw new ProAdapterException(ProFailure.InvalidResponse);
            return new(Map(rows));
        }
        if (party.Kind != PartyKind.Supplier) throw new ProAdapterException(ProFailure.ForeignCompany);
        var documents = await purchases.ReadPurchasesAsync(party, today.AddMonths(-12), today.AddDays(1), token).ConfigureAwait(false);
        if (documents.Message is not null)
            return new([], "Die Einkaufsbelege für die Projektzuordnung konnten nicht gelesen werden.") { IsComplete = false };
        var references = documents.Items.Select(item => item.ProjectReference).OfType<string>()
            .Where(reference => !string.IsNullOrWhiteSpace(reference)).ToHashSet(StringComparer.Ordinal);
        if (references.Count == 0) return new([], "Einkaufsbelege der letzten zwölf Monate enthalten keine Projektzuordnung für diesen Lieferanten.");
        var resolved = new List<Project>();
        foreach (var batch in references.Chunk(40))
        {
            var rows = await ReadAsync(party, "projectNumber: { in: " + JsonSerializer.Serialize(batch) + " }", token).ConfigureAwait(false);
            if (rows.Any(row => row.Number is null || !batch.Contains(row.Number, StringComparer.Ordinal)))
                throw new ProAdapterException(ProFailure.InvalidResponse);
            resolved.AddRange(rows.GroupBy(row => row.Number, StringComparer.Ordinal).Where(group => group.Count() == 1)
                .Select(group => group.Single()));
        }
        var message = resolved.Count != references.Count
            ? "Einige Projektreferenzen aus Einkaufsbelegen fehlen in Lexware Pro oder sind mehrdeutig."
            : "Zuordnung über Einkaufsbelege der letzten zwölf Monate.";
        return new(Map(resolved), message) { IsComplete = resolved.Count == references.Count };
    }

    private async Task<Project[]> ReadAsync(PartyKey party, string filter, CancellationToken token)
    {
        var query = "query PartyProjects { projects(where: { " + filter +
            " }) { id projectNumber projectName description customerNumber actualStartDate actualEndDate completed } }";
        var response = await session.ReadCompanyAsync<GqlResponse<ProjectResult>>(party.Company,
            (client, apiToken, ct) => client.CallApiWithTokenAsync<GqlResponse<ProjectResult>>(apiToken, query, ct), token).ConfigureAwait(false);
        if (response is not { IsSuccess: true, Data.Projects: { } rows } || rows.Any(row => row is null || row.Id <= 0)
            || rows.Select(row => row.Id).Distinct().Count() != rows.Length)
            throw new ProAdapterException(ProFailure.InvalidResponse);
        return rows;
    }

    private static ImmutableArray<PartyProject> Map(IEnumerable<Project> projects) => projects.OrderBy(project => project.Number, StringComparer.Ordinal)
        .ThenBy(project => project.Id)
        .Select(project => new PartyProject(project.Number, project.Name,
            project.ActualStartDate is { } start ? DateOnly.FromDateTime(start) : null,
            project.ActualEndDate is { } end ? DateOnly.FromDateTime(end) : null,
            project.Completed is { } completed ? completed != 0 : null)
            { Description = project.Description }).ToImmutableArray();

    private sealed class ProjectResult
    {
        [JsonPropertyName("projects")] public Project[]? Projects { get; set; }
    }
}
