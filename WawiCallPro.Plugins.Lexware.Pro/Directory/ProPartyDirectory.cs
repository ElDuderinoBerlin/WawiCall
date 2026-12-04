using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Common;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugins.Lexware.Pro;

/// <summary>Reads detached master data with explicit company scope and without financial or bank fields.</summary>
public sealed class ProPartyDirectory(IProApiSession session)
{
    private readonly int[] _unsupportedFields = new int[2];

    public async Task<PartyPage> GetPartiesAsync(PartyQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Company);
        ArgumentNullException.ThrowIfNull(query.Page);
        if (query.Kind is { } kind && !Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(query));
        var parties = new List<Party>();
        foreach (var ownerKind in OwnerKinds(query.Kind))
        {
            var root = ownerKind == PartyKind.Customer ? "customers" : "suppliers";
            var response = await ReadPartyAsync<PartyListResponse>(query.Company, ownerKind,
                fields => "query { parties: " + root + " { " + fields + " } }", cancellationToken).ConfigureAwait(false);
            var owners = response.Data?.Parties ?? throw InvalidResponse();
            var ids = new HashSet<int>();
            foreach (var owner in owners)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (owner is null || !ids.Add(owner.Id)) throw InvalidResponse();
                parties.AddRange(Map(query.Company, ownerKind, owner));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var filtered = parties.Where(party => (query.Kind is null || party.Key.Kind == query.Kind)
            && (string.IsNullOrEmpty(query.SearchText) || Contains(party.DisplayName, query.SearchText)
                || Contains(party.Number, query.SearchText) || Contains(party.Email, query.SearchText)
                || PartyPhoneSearch.Matches(party, query.SearchText)))
            .OrderBy(party => party.Key.Kind).ThenBy(party => party.Key.OwnerExternalId, StringComparer.Ordinal)
            .ThenBy(party => party.Key.ExternalId, StringComparer.Ordinal)
            .Skip(query.Page.Offset).Take(query.Page.Limit + 1).ToImmutableArray();
        cancellationToken.ThrowIfCancellationRequested();
        return new PartyPage(query.Company, new Page<Party>(filtered.Take(query.Page.Limit).ToImmutableArray(), filtered.Length > query.Page.Limit));
    }

    public async Task<Party?> GetPartyAsync(PartyKey key, CancellationToken cancellationToken) =>
        (await GetRelatedPartiesAsync(key, cancellationToken).ConfigureAwait(false)).SingleOrDefault(candidate => candidate.Key == key);

    public async Task<ImmutableArray<Party>> GetRelatedPartiesAsync(PartyKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        cancellationToken.ThrowIfCancellationRequested();
        var ownerKind = key.Kind is PartyKind.Customer or PartyKind.CustomerContact ? PartyKind.Customer : PartyKind.Supplier;
        var ownerId = key.OwnerExternalId ?? key.ExternalId;
        // Numeric source IDs are canonical; do not alias opaque keys such as "01" to another record.
        if (!int.TryParse(ownerId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0
            || id.ToString(CultureInfo.InvariantCulture) != ownerId)
            throw new ProAdapterException(ProFailure.InvalidResponse);
        var root = ownerKind == PartyKind.Customer ? "customer" : "supplier";
        var response = await ReadPartyAsync<PartyDetailResponse>(key.Company, ownerKind,
            fields => "query { party: " + root + "(id: " + ownerId + ") { " + fields + " } }", cancellationToken).ConfigureAwait(false);
        var data = response.Data ?? throw InvalidResponse();
        cancellationToken.ThrowIfCancellationRequested();
        if (data.Party is null) return [];
        if (data.Party.Id != id) throw InvalidResponse();
        var parties = Map(key.Company, ownerKind, data.Party).ToImmutableArray();
        cancellationToken.ThrowIfCancellationRequested();
        return parties;
    }

    private async Task<T> ReadPartyAsync<T>(CompanyKey company, PartyKind role, Func<string, string> query,
        CancellationToken cancellationToken) where T : class
    {
        var index = role == PartyKind.Customer ? 0 : 1;
        var requested = role == PartyKind.Customer
            ? ProPartyOptionalFields.Inactive | ProPartyOptionalFields.AddressOwner : ProPartyOptionalFields.Inactive;
        var omitted = (ProPartyOptionalFields)Volatile.Read(ref _unsupportedFields[index]);
        while (true)
        {
            var document = query(ProPartyAddresses.Fields(role, omitted));
            try
            {
                return await session.ReadCompanyAsync<T>(company,
                    (client, token, ct) => client.CallApiWithTokenAsync<T>(token, document, ct), cancellationToken).ConfigureAwait(false);
            }
            catch (ProAdapterException error) when ((error.UnsupportedPartyFields & requested & ~omitted) != 0)
            {
                // Retry a read only after validation identifies a field to remove. A new session rechecks capabilities.
                var rejected = error.UnsupportedPartyFields & requested;
                omitted = rejected | (ProPartyOptionalFields)Interlocked.Or(ref _unsupportedFields[index], (int)rejected);
            }
        }
    }

    private static IEnumerable<Party> Map(CompanyKey company, PartyKind kind, PartyRecord owner)
    {
        if (owner.Id <= 0 || owner.Number is null || owner.ContactPersons is null) throw InvalidResponse();
        var id = owner.Id.ToString(CultureInfo.InvariantCulture);
        var sourceType = kind == PartyKind.Customer ? "fk_kunde" : "fk_lieferant";
        var address = owner.InvoiceAddress;
        var inactive = owner.Inactive is not null and not 0;
        var addresses = ProPartyAddresses.Map(owner, kind);
        var parties = new List<Party>
        {
            new()
            {
                Key = new PartyKey(company, kind, id), Number = owner.Number,
                Source = new SourceRecord(sourceType, id),
                DisplayName = DisplayName(address?.Company, address?.FirstName, address?.LastName, owner.Matchcode, owner.Number, id),
                Email = address?.Email, Emails = ProPartyAddresses.Emails(owner, kind), ContactFieldsVersion = Party.CurrentContactFieldsVersion, IsInactive = inactive,
                Addresses = addresses,
                // The source has no declared timezone for unspecified/local timestamps.
                SourceUpdatedAtUtc = owner.ModifiedDate is { Kind: DateTimeKind.Utc } utc ? new DateTimeOffset(utc) : null
            }
        };
        var contactIds = new HashSet<int>();
        foreach (var contact in owner.ContactPersons)
        {
            if (contact is null || contact.Id <= 0 || !contactIds.Add(contact.Id)) throw InvalidResponse();
            var contactId = contact.Id.ToString(CultureInfo.InvariantCulture);
            parties.Add(new Party
            {
                Key = new PartyKey(company, kind == PartyKind.Customer ? PartyKind.CustomerContact : PartyKind.SupplierContact, contactId, id),
                Source = new SourceRecord("fk_kontaktperson", contactId),
                DisplayName = DisplayName(null, contact.FirstName, contact.LastName, contact.Email1, null, contactId),
                Email = contact.Email1, Emails = ContactEmails(contact, contactId), ContactFieldsVersion = Party.CurrentContactFieldsVersion, IsInactive = inactive,
                Phones = ContactPhones(contact, contactId),
                Addresses = ContactAddresses(contact, addresses)
            });
        }
        return parties;
    }

    private static IEnumerable<PartyKind> OwnerKinds(PartyKind? kind)
        => kind switch
        {
            PartyKind.Customer or PartyKind.CustomerContact => [PartyKind.Customer],
            PartyKind.Supplier or PartyKind.SupplierContact => [PartyKind.Supplier],
            _ => [PartyKind.Customer, PartyKind.Supplier]
        };

    private static bool Contains(string? value, string search) => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true;
    private static string DisplayName(string? company, string? first, string? last, string? matchcode, string? number, string id)
    {
        var person = string.Join(" ", new[] { first, last }.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.Trim()));
        return new[] { company, person, matchcode, number, id }.First(value => !string.IsNullOrWhiteSpace(value))!;
    }
    private static ProAdapterException InvalidResponse() => new(ProFailure.InvalidResponse);

    private static ImmutableArray<PartyEmail> ContactEmails(ContactPerson contact, string id) =>
        new[] { (contact.Email1, "email1"), (contact.Email2, "email2") }
            .Where(value => !string.IsNullOrWhiteSpace(value.Item1))
            .Select(value => new PartyEmail(value.Item1!, new SourceField("fk_kontaktperson", id, value.Item2))).ToImmutableArray();

    private static ImmutableArray<PartyPhone> ContactPhones(ContactPerson contact, string id)
    {
        var values = new[] { (contact.Phone1, PhoneKind.Telephone, "phone1"), (contact.Phone2, PhoneKind.Telephone, "phone2"),
            (contact.Mobil, PhoneKind.Mobile, "mobil"), (contact.Fax, PhoneKind.Fax, "fax") };
        return values.Where(value => !string.IsNullOrWhiteSpace(value.Item1))
            .Select(value => new PartyPhone(value.Item1!, value.Item2, new SourceField("fk_kontaktperson", id, value.Item3))).ToImmutableArray();
    }

    private static ImmutableArray<PartyAddress> ContactAddresses(ContactPerson contact, ImmutableArray<PartyAddress> addresses)
    {
        if (contact.ContactPersonAddressType is null or ContactPersonAddressType.None) return [];
        var address = contact.ContactPersonAddressType switch
        {
            ContactPersonAddressType.InvoiceAddress => addresses.SingleOrDefault(value => value.Kind == AddressKind.Billing),
            ContactPersonAddressType.ShippingAddress => addresses.SingleOrDefault(value => value.Kind == AddressKind.Shipping),
            ContactPersonAddressType.OrderAddress => addresses.SingleOrDefault(value => value.Source?.FieldName == "orderAddress"),
            ContactPersonAddressType.AdditionalAddress => addresses.SingleOrDefault(value => value.Source?.RecordType == "fk_anschrift"
                && value.ExternalId == contact.AdditionalAddressId?.ToString(CultureInfo.InvariantCulture)),
            _ => throw InvalidResponse()
        };
        if (address is null) throw InvalidResponse();
        // The shared postal location does not make the owner's general telephone numbers contact numbers.
        return [address with { Kind = AddressKind.Contact, Phones = [] }];
    }

    // Required fields distinguish a confirmed empty/not-found result from a malformed successful response.
    public sealed class PartyListResponse { [JsonPropertyName("data")] public PartyListData? Data { get; set; } }
    public sealed class PartyListData { [JsonRequired, JsonPropertyName("parties")] public List<PartyRecord>? Parties { get; set; } }
    public sealed class PartyDetailResponse { [JsonPropertyName("data")] public PartyDetailData? Data { get; set; } }
    public sealed class PartyDetailData { [JsonRequired, JsonPropertyName("party")] public PartyRecord? Party { get; set; } }
    public sealed class PartyRecord
    {
        private PartyName? _orderAddress;
        [JsonRequired, JsonPropertyName("id")] public int Id { get; set; }
        [JsonRequired, JsonPropertyName("number")] public string? Number { get; set; }
        [JsonPropertyName("matchcode")] public string? Matchcode { get; set; }
        [JsonPropertyName("inactive")] public int? Inactive { get; set; }
        [JsonPropertyName("modifiedDate")] public DateTime? ModifiedDate { get; set; }
        [JsonPropertyName("electronicInvoiceRecipientEmail")] public string? ElectronicInvoiceRecipientEmail { get; set; }
        [JsonPropertyName("useElectronicInvoiceRecipientEmail")] public int? UseElectronicInvoiceRecipientEmail { get; set; }
        [JsonRequired, JsonPropertyName("invoiceAddress")] public PartyName? InvoiceAddress { get; set; }
        [JsonRequired, JsonPropertyName("shippingAddress")] public PartyName? ShippingAddress { get; set; }
        [JsonPropertyName("orderAddress")] public PartyName? OrderAddress { get => _orderAddress; set { _orderAddress = value; HasOrderAddress = true; } }
        [JsonIgnore] public bool HasOrderAddress { get; private set; }
        [JsonPropertyName("additionalAddresses")] public List<PartyName>? AdditionalAddresses { get; set; }
        [JsonRequired, JsonPropertyName("contactPersons")] public List<ContactPerson>? ContactPersons { get; set; }
    }
    public sealed class PartyName
    {
        [JsonPropertyName("id")] public int? Id { get; set; }
        [JsonPropertyName("businessPartnerId")] public int? BusinessPartnerId { get; set; }
        [JsonPropertyName("company")] public string? Company { get; set; }
        [JsonPropertyName("firstName")] public string? FirstName { get; set; }
        [JsonPropertyName("lastName")] public string? LastName { get; set; }
        [JsonPropertyName("email")] public string? Email { get; set; }
        [JsonPropertyName("email2")] public string? Email2 { get; set; }
        [JsonPropertyName("street")] public string? Street { get; set; }
        [JsonPropertyName("houseNumber")] public string? HouseNumber { get; set; }
        [JsonPropertyName("extension")] public string? Extension { get; set; }
        [JsonPropertyName("postalcode")] public string? Postalcode { get; set; }
        [JsonPropertyName("city")] public string? City { get; set; }
        [JsonPropertyName("country")] public string? Country { get; set; }
        [JsonPropertyName("telephone")] public string? Telephone { get; set; }
        [JsonPropertyName("telephone2")] public string? Telephone2 { get; set; }
        [JsonPropertyName("telephone3")] public string? Telephone3 { get; set; }
        [JsonPropertyName("cellphone")] public string? Cellphone { get; set; }
        [JsonPropertyName("fax")] public string? Fax { get; set; }
        [JsonPropertyName("exists")] public bool? Exists { get; set; }
    }
}
