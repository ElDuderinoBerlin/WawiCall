using System.Globalization;
using Dapper;
using Quantarix.Pcfk.DataAccess.Sql;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

public sealed partial class FinOfficeBusinessDirectory
{
    public async Task<PartyMasterData?> GetMasterDataAsync(PartyKey key, CancellationToken cancellationToken)
    {
        if (sessions is not IFinOfficeCompanyWriter || key.Kind is not (PartyKind.Customer or PartyKind.Supplier)) return null;
        var party = await parties.GetPartyAsync(key, cancellationToken).ConfigureAwait(false);
        var address = party?.Addresses.SingleOrDefault(value => value.Kind == AddressKind.Billing);
        return party is not null && address is not null ? new PartyMasterData(party, address) : null;
    }

    public async Task<PartyMasterData> SaveMasterDataAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken cancellationToken)
    {
        if (sessions is not IFinOfficeCompanyWriter writer) throw new NotSupportedException();
        var key = original.Party.Key;
        var role = key.Kind switch
        {
            PartyKind.Customer => 0,
            PartyKind.Supplier => 1,
            _ => throw new FinOfficeAdapterException(FinOfficeFailure.ForeignCompany)
        };
        if (!int.TryParse(key.ExternalId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || id <= 0 || id.ToString(CultureInfo.InvariantCulture) != key.ExternalId)
            throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);

        var fields = original.Fields;
        var values = new (string Column, string Previous, string Value, int MaxLength)[]
        {
            ("szFirma", fields.Company, changes.Company, 60), ("szVorName", fields.FirstName, changes.FirstName, 35),
            ("szName", fields.LastName, changes.LastName, 35), ("szStrasse", fields.Street, changes.Street, 35),
            ("szPLZ", fields.PostalCode, changes.PostalCode, 10), ("szOrt", fields.City, changes.City, 35),
            ("szTel1", fields.Telephone, changes.Telephone, 20), ("szEMail", fields.Email, changes.Email, 60)
        };
        const string select = """
            SELECT trim(replace(coalesce(szFirma,''),char(0),'')) AS Company,
              trim(replace(coalesce(szVorName,''),char(0),'')) AS FirstName,
              trim(replace(coalesce(szName,''),char(0),'')) AS LastName,
              trim(replace(coalesce(szStrasse,''),char(0),'')) AS Street,
              trim(replace(coalesce(szPLZ,''),char(0),'')) AS PostalCode,
              trim(replace(coalesce(szOrt,''),char(0),'')) AS City,
              trim(replace(coalesce(szTel1,''),char(0),'')) AS Telephone,
              trim(replace(coalesce(szEMail,''),char(0),'')) AS Email
            FROM fk_kd_view WHERE lNr = @id AND iKennung = @role
            """;

        var parameters = new DynamicParameters(new { id, role });
        var assignments = new List<string>();
        foreach (var value in values.Where(value => value.Previous != value.Value))
        {
            if (value.Value.Length > value.MaxLength)
                throw new PartyMasterDataValidationException($"Ein Feld überschreitet die in Financial Office zulässige Länge von {value.MaxLength} Zeichen.");
            assignments.Add(value.Column + " = @" + value.Column);
            parameters.Add(value.Column, PcfkDbString.Ansi(value.Value, value.MaxLength));
        }

        if (assignments.Count != 0)
        {
            assignments.Add("datGeaendert = @changedOn");
            parameters.Add("changedOn", PcfkDateTimeConverter.ToLxDate(DateOnly.FromDateTime(DateTime.Today)));
            await writer.WriteAsync(key.Company, async (connection, transaction, token) =>
            {
                var current = await connection.QuerySingleOrDefaultAsync<PartyMasterFields>(
                    new CommandDefinition(select, parameters, transaction, cancellationToken: token)).ConfigureAwait(false);
                if (current != fields) throw new PartyMasterDataConflictException();
                await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE fk_kd_view SET " + string.Join(", ", assignments) + " WHERE lNr = @id AND iKennung = @role",
                    parameters, transaction, cancellationToken: token)).ConfigureAwait(false);
                var verified = await connection.QuerySingleOrDefaultAsync<PartyMasterFields>(
                    new CommandDefinition(select, parameters, transaction, cancellationToken: token)).ConfigureAwait(false);
                if (verified != changes) throw new FinOfficeAdapterException(FinOfficeFailure.WriteFailed);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }

        return await GetMasterDataAsync(key, cancellationToken).ConfigureAwait(false)
            ?? throw new FinOfficeAdapterException(FinOfficeFailure.InvalidCatalog);
    }
}
