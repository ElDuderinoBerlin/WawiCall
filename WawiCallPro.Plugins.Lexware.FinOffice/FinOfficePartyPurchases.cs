using System.Collections.Immutable;
using System.Globalization;
using Dapper;
using Quantarix.Pcfk.Core.Enums;
using Quantarix.Pcfk.DataAccess.Sql;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

internal sealed class FinOfficePartyPurchases(IFinOfficeCompanySession sessions) : IPartyPurchaseSource
{
    public async Task<PartyBusinessList<PartyPurchase>> ReadPurchasesAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (party.Kind == PartyKind.Customer)
            return new([], "Für Kunden bietet FinOffice keine eindeutige Zuordnung zu Einkaufsbelegen.");
        if (party.Kind != PartyKind.Supplier) throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany);
        if (from >= before) throw new ArgumentOutOfRangeException(nameof(from));
        if (!int.TryParse(party.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
            id.ToString(CultureInfo.InvariantCulture) != party.ExternalId)
            throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);
        return await sessions.ReadAsync(party.Company, async (connection, ct) =>
        {
            var rows = await connection.QueryAsync<PurchaseRow>(new CommandDefinition("""
                WITH purchases AS (
                    SELECT a.lNr AS Id, a.lBelegNr AS Number, a.iKennung AS Kind, a.lProjektNr AS ProjectId,
                           COALESCE(NULLIF(a.datErfass, 0), a.datBeleg) AS EntryDate
                    FROM fk_auf_view a JOIN fk_kd_view supplier ON supplier.lNr = a.lKunde
                    WHERE supplier.lNr = @id AND supplier.iKennung = 1
                      AND a.iKennung IN @kinds AND COALESCE(a.fStorniert, 0) = 0
                )
                SELECT Number, Kind, ProjectId, EntryDate FROM purchases
                WHERE EntryDate >= @fromDate AND EntryDate < @beforeDate
                ORDER BY EntryDate DESC, Id
                """, new
            {
                id,
                kinds = new[] { (int)OrderType.Bestellung, (int)OrderType.Wareneingang, (int)OrderType.Eingangsrechnung },
                fromDate = PcfkDateTimeConverter.ToLxDate(from), beforeDate = PcfkDateTimeConverter.ToLxDate(before)
            }, cancellationToken: ct)).ConfigureAwait(false);
            var result = ImmutableArray.CreateBuilder<PartyPurchase>();
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                var kind = row.Kind switch
                {
                    OrderType.Bestellung => PartyPurchaseKind.Order,
                    OrderType.Wareneingang => PartyPurchaseKind.GoodsReceipt,
                    OrderType.Eingangsrechnung => PartyPurchaseKind.Invoice,
                    _ => throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog)
                };
                var date = PcfkDateTimeConverter.FromLxDate(row.EntryDate) ?? throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);
                result.Add(new(row.Number.ToString(CultureInfo.InvariantCulture), date, kind,
                    row.ProjectId is > 0 ? row.ProjectId.Value.ToString(CultureInfo.InvariantCulture) : null));
            }
            return new PartyBusinessList<PartyPurchase>(result.ToImmutable());
        }, token).ConfigureAwait(false);
    }

    private sealed class PurchaseRow
    {
        public int Number { get; set; }
        public OrderType Kind { get; set; }
        public int? ProjectId { get; set; }
        public int EntryDate { get; set; }
    }
}
