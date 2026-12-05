using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyRecordPage : XtraUserControl, IPartyRecordView
{
    public PartyRecordPage() => InitializeComponent();

    private void StopEditing()
    {
        if (_editingLifetime.IsCancellationRequested) return;
        _editingLifetime.Cancel();
        _editingLifetime.Dispose();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Party? Owner { get; private set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Party? SelectedParty { get; private set; }

    internal void Bind(Party owner, Party selected, IEnumerable<Party> contacts, IReadOnlyList<PartyRecordSection> sections)
    {
        Owner = owner;
        SelectedParty = selected;
        details.SuspendLayout();
        try
        {
            Add("Geschäftspartner", Lines(owner.DisplayName,
                string.IsNullOrWhiteSpace(owner.Number) ? null : "Nummer " + owner.Number,
                owner.IsInactive ? "Inaktiv" : null, Communications(owner.Phones, owner.Emails.Select(email => email.OriginalValue).Append(owner.Email))));
            foreach (var address in owner.Addresses)
                Add(AddressTitle(address), FormatAddress(address));
            var people = contacts.OrderByDescending(contact => contact.Key == selected.Key)
                .ThenBy(contact => contact.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (people.Length == 0) Add("Kontaktpersonen", "Keine Kontaktpersonen hinterlegt.");
            foreach (var contact in people)
            {
                if (sections.SingleOrDefault(section => section.ContactId == contact.Key.ExternalId) is { } editor)
                {
                    AddSection(editor);
                    continue;
                }
                var heading = contact.Key == selected.Key ? "Kontakt im Gespräch" : "Kontaktperson";
                Add(heading, Lines(contact.DisplayName,
                    Communications(contact.Phones, contact.Emails.Select(email => email.OriginalValue).Append(contact.Email)),
                    Lines(contact.Addresses.Select(FormatAddress).ToArray())));
            }
            foreach (var section in sections.Where(section => section.ContactId is null)) AddSection(section);
        }
        finally { details.ResumeLayout(); }
    }

    private void Add(string heading, string value)
    {
        if (value.Length == 0) return;
        var title = new LabelControl { Text = heading, Anchor = AnchorStyles.Top | AnchorStyles.Left, Margin = new Padding(3, 5, 16, 5) };
        title.Appearance.FontStyleDelta = FontStyle.Bold;
        var body = new LabelControl
        {
            Text = value, AutoSizeMode = LabelAutoSizeMode.Vertical,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(3, 5, 3, 8)
        };
        body.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        var row = details.RowCount++;
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        details.Controls.Add(title, 0, row);
        details.Controls.Add(body, 1, row);
        _recordDisplayRows.Add((title, body));
    }

    private static string AddressTitle(PartyAddress address) => address.Source?.FieldName == "orderAddress"
        ? "Bestelladresse" : address.Kind switch
        {
            AddressKind.Billing => "Rechnungsadresse",
            AddressKind.Shipping => "Lieferadresse",
            AddressKind.Contact => "Kontaktadresse",
            _ => "Zusatzanschrift"
        };

    private static string FormatAddress(PartyAddress address) => Lines(address.CompanyName,
        Words(address.FirstName, address.LastName), address.AddressLine2, Words(address.Street, address.HouseNumber),
        Words(address.PostalCode, address.City), address.Country ?? address.CountryCode,
        Communications(address.Phones, [address.Email]));

    private static string Communications(IEnumerable<PartyPhone> phones, IEnumerable<string?> emails) => Lines(
        Lines(phones.DistinctBy(phone => (phone.Kind, phone.OriginalValue)).Select(phone =>
            (phone.Kind switch { PhoneKind.Mobile => "Mobil", PhoneKind.Fax => "Fax", _ => "Telefon" }) + "  " + phone.OriginalValue).ToArray()),
        Lines(emails.Where(email => !string.IsNullOrWhiteSpace(email)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(email => "E-Mail  " + email).ToArray()));

    private static string Lines(params string?[] values) =>
        string.Join(Environment.NewLine, values.Where(value => !string.IsNullOrWhiteSpace(value)));

    private static string Words(params string?[] values) =>
        string.Join(" ", values.Where(value => !string.IsNullOrWhiteSpace(value)));
}
