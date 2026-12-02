using System.Collections.Immutable;
using System.Globalization;
using Dapper;
using Quantarix.Pcfk.Core.Enums;
using Quantarix.Pcfk.DataAccess.Sql;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

internal sealed class FinOfficePartyOrders(IFinOfficeCompanySession sessions) : IPartyOrderSource
{
    public Task<ImmutableArray<PartyOrder>> ReadOrdersAsync(PartyKey party, DateOnly from, DateOnly before, CancellationToken cancellationToken)
    {
        var (role, orderType) = party.Kind switch
        {
            PartyKind.Customer => (0, OrderType.Auftragsbestaetigung),
            PartyKind.Supplier => (1, OrderType.Bestellung),
            _ => throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany)
        };
        if (from >= before) throw new ArgumentOutOfRangeException(nameof(from));
        if (!int.TryParse(party.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var partnerId) || partnerId <= 0 ||
            partnerId.ToString(CultureInfo.InvariantCulture) != party.ExternalId)
            throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);

        return sessions.ReadAsync(party.Company, async (connection, token) =>
        {
            // The partner and position foreign keys remain stable when visible numbers change or are reused.
            var rows = await connection.QueryAsync<OrderRow>(new CommandDefinition("""
                WITH orders AS (
                    SELECT a.lNr AS OrderId, a.lBelegNr AS OrderNumber,
                           COALESCE(NULLIF(a.datErfass, 0), a.datBeleg) AS EntryDate
                    FROM fk_auf_view a
                    JOIN fk_kd_view partner ON partner.lNr = a.lKunde
                    WHERE a.lKunde = @partnerId AND partner.iKennung = @role
                      AND a.iKennung = @orderType AND COALESCE(a.fStorniert, 0) = 0
                )
                SELECT a.OrderId, a.OrderNumber, a.EntryDate, p.lNr AS PositionId, p.iPos AS PositionNumber,
                       p.lArtikelNr AS ArticleId, p.szArtikelNr AS ArticleNumber, p.szBezeichnung AS Description,
                       p.szText AS PositionText, p.szEinheit AS Unit, p.dftMenge AS Quantity, p.iTyp AS PositionType
                FROM orders a LEFT JOIN fk_plst_view p ON p.lAuftrNr = a.OrderId
                WHERE a.EntryDate >= @fromDate AND a.EntryDate < @beforeDate
                ORDER BY a.EntryDate DESC, a.OrderId, p.iLfdNr, p.lNr
                """, new
            {
                partnerId, role, orderType = (int)orderType, fromDate = PcfkDateTimeConverter.ToLxDate(from),
                beforeDate = PcfkDateTimeConverter.ToLxDate(before)
            }, cancellationToken: token)).ConfigureAwait(false);

            var result = ImmutableArray.CreateBuilder<PartyOrder>();
            foreach (var group in rows.GroupBy(row => row.OrderId))
            {
                token.ThrowIfCancellationRequested();
                var header = group.First();
                if (header.OrderId <= 0 || PcfkDateTimeConverter.FromLxDate(header.EntryDate) is not { } entry)
                    throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);
                var positions = group.Where(row => row.PositionId.HasValue).Select(row => new PartyOrderPosition(
                    row.PositionNumber?.ToString(CultureInfo.InvariantCulture), row.ArticleId is > 0 ? row.ArticleId : null,
                    Clean(row.ArticleNumber), Clean(row.Description) ?? Clean(row.PositionText), Clean(row.Unit),
                    row.Quantity is { } quantity ? (decimal)quantity : null)
                {
                    CountsAsOrderedArticle = row.PositionType is PositionType.STAMM or PositionType.MAN or PositionType.DATANORM
                }).ToImmutableArray();
                result.Add(new(header.OrderId, header.OrderNumber.ToString(CultureInfo.InvariantCulture), entry, positions));
            }
            return result.ToImmutable();
        }, cancellationToken);
    }

    private static string? Clean(string? value)
    {
        var text = value?.Split('\0', 2)[0].Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private sealed class OrderRow
    {
        public int OrderId { get; set; }
        public int OrderNumber { get; set; }
        public int EntryDate { get; set; }
        public int? PositionId { get; set; }
        public int? PositionNumber { get; set; }
        public PositionType? PositionType { get; set; }
        public int? ArticleId { get; set; }
        public string? ArticleNumber { get; set; }
        public string? Description { get; set; }
        public string? PositionText { get; set; }
        public string? Unit { get; set; }
        public double? Quantity { get; set; }
    }
}
