using System.Collections.Immutable;
using System.Globalization;
using Dapper;
using Quantarix.Pcfk.Core.Enums;
using Quantarix.Pcfk.DataAccess.Sql;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

internal sealed class FinOfficePartyProjects(IFinOfficeCompanySession sessions) : IPartyProjectSource
{
    public Task<PartyBusinessList<PartyProject>> ReadProjectsAsync(PartyKey party, DateOnly today, CancellationToken token)
    {
        var customer = party.Kind switch
        {
            PartyKind.Customer => true,
            PartyKind.Supplier => false,
            _ => throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany)
        };
        if (!int.TryParse(party.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
            id.ToString(CultureInfo.InvariantCulture) != party.ExternalId)
            throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);

        return sessions.ReadAsync(party.Company, async (connection, ct) =>
        {
            const string projection = """
                SELECT p.szProjektNr AS Number, p.szBezeichnung AS Name, p.datStartIst AS StartDate,
                       p.datEndeIst AS EndDate, p.fAbgeschlossen AS Completed
                FROM fk_prj_view p
                """;
            var predicate = customer ? """
                WHERE EXISTS (SELECT 1 FROM fk_kd_view customer
                              WHERE customer.lNr = @id AND customer.iKennung = 0 AND p.lKunde = customer.lNr)
                """ : """
                WHERE p.lNr > 0 AND EXISTS (
                    SELECT 1 FROM fk_auf_view a JOIN fk_kd_view supplier ON supplier.lNr = a.lKunde
                    WHERE supplier.lNr = @id AND supplier.iKennung = 1 AND a.lProjektNr = p.lNr
                      AND a.iKennung IN @kinds AND COALESCE(a.fStorniert, 0) = 0
                      AND COALESCE(NULLIF(a.datErfass, 0), a.datBeleg) >= @fromDate
                      AND COALESCE(NULLIF(a.datErfass, 0), a.datBeleg) < @beforeDate)
                """;
            var rows = await connection.QueryAsync<ProjectRow>(new CommandDefinition(projection + "\n" + predicate + "\nORDER BY p.szProjektNr, p.lNr",
                new
                {
                    id,
                    kinds = new[] { (int)OrderType.Bestellung, (int)OrderType.Wareneingang, (int)OrderType.Eingangsrechnung },
                    fromDate = PcfkDateTimeConverter.ToLxDate(today.AddMonths(-12)),
                    beforeDate = PcfkDateTimeConverter.ToLxDate(today.AddDays(1))
                }, cancellationToken: ct)).ConfigureAwait(false);
            var projects = rows.Select(row => new PartyProject(row.Number?.Split('\0', 2)[0].Trim(), row.Name?.Split('\0', 2)[0].Trim(),
                PcfkDateTimeConverter.FromLxDate(row.StartDate), PcfkDateTimeConverter.FromLxDate(row.EndDate),
                row.Completed is { } completed ? completed != 0 : null)).ToImmutableArray();
            var message = customer ? null : projects.IsEmpty
                ? "Einkaufsbelege der letzten zwölf Monate enthalten keine auflösbare Projektzuordnung für diesen Lieferanten."
                : "Zuordnung über Einkaufsbelege der letzten zwölf Monate.";
            return new PartyBusinessList<PartyProject>(projects, message);
        }, token);
    }

    private sealed class ProjectRow
    {
        public string? Number { get; set; }
        public string? Name { get; set; }
        public int? StartDate { get; set; }
        public int? EndDate { get; set; }
        public int? Completed { get; set; }
    }
}
