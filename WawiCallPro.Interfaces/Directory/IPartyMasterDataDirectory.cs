using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Interfaces.Directory;

/// <summary>Optional master-data editing offered by a product plugin for its own company and record.</summary>
public interface IPartyMasterDataDirectory : IBusinessDirectory
{
    Task<PartyMasterData?> GetMasterDataAsync(PartyKey key, CancellationToken cancellationToken);
    Task<PartyMasterData> SaveMasterDataAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken cancellationToken);
}

/// <summary>Current source snapshot and the address that the plugin offers for editing.</summary>
public sealed record PartyMasterData(Party Party, PartyAddress Address)
{
    public PartyMasterFields Fields => new(Address.CompanyName?.Trim() ?? "", Address.FirstName?.Trim() ?? "",
        Address.LastName?.Trim() ?? "", Address.Street?.Trim() ?? "", Address.PostalCode?.Trim() ?? "",
        Address.City?.Trim() ?? "", Address.Phones.FirstOrDefault(phone =>
            phone.Source.FieldName == "szTel1" || phone.Source.FieldName.EndsWith(".telephone", StringComparison.Ordinal))?.OriginalValue.Trim() ?? "",
        Address.Email?.Trim() ?? "");
}

public sealed record PartyMasterFields(string Company, string FirstName, string LastName, string Street, string PostalCode,
    string City, string Telephone, string Email);

public sealed class PartyMasterDataConflictException()
    : Exception("Die Stammdaten wurden in der Warenwirtschaft geändert. Bitte die Bearbeitung abbrechen und die Stammdaten erneut öffnen.");

public sealed class PartyMasterDataValidationException(string message) : Exception(message);
