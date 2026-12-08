using DevExpress.XtraEditors;
using DevExpress.XtraBars.Navigation;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyRecordPage : XtraUserControl, IPartyRecordView
{
    public PartyRecordPage()
    {
        InitializeComponent();
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        details.SizeChanged += RecordLayout_Changed;
        sections.QueryElementIndent += (_, e) => e.Indent = 0;
        sections.SizeChanged += SectionExpansion_Changed;
        sections.LookAndFeel.StyleChanged += RecordLayout_Changed;
        FontChanged += RecordLayout_Changed;
        DpiChangedAfterParent += RecordLayout_Changed;
    }

    public void UseHostScrolling()
    {
        if (details.Parent == pageLayout) return;
        SuspendLayout();
        pageLayout.SuspendLayout();
        try
        {
            pageLayout.Controls.Remove(scroll);
            pageLayout.Controls.Add(details, 0, 0);
            scroll.Dispose();
            pageLayout.RowStyles[0].SizeType = SizeType.AutoSize;
            pageLayout.AutoSize = true;
            pageLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pageLayout.Dock = DockStyle.Top;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }
        finally
        {
            pageLayout.ResumeLayout();
            ResumeLayout();
        }
    }

    private bool _aligningFields;

    private void RecordLayout_Changed(object? sender, EventArgs e) => AlignFields();

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int LabelColumnWidth => (int)details.ColumnStyles[0].Width;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Point FieldLabelOrigin => details.PointToScreen(new Point(_fieldLabelInset, 0));
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Point FieldValueOrigin => details.PointToScreen(new Point(LabelColumnWidth +
        (_additionalSections.Values.FirstOrDefault()?.GetControlFromPosition(1, 0)?.Margin.Left ?? 0), 0));
    private int _fieldLabelInset;
    public event EventHandler? FieldAlignmentChanged;

    private void AlignFields()
    {
        if (_aligningFields || IsDisposed) return;
        _aligningFields = true;
        try
        {
            var oldColumnWidth = LabelColumnWidth;
            var oldInset = _fieldLabelInset;
            var headerInset = Math.Max(LogicalToDeviceUnits(4), _additionalSections.Keys
                .Where(item => item.Expanded).Select(item => sections.Left + item.ContentContainer.Left).DefaultIfEmpty().Max());
            var available = Math.Max(1, details.ClientSize.Width - details.Padding.Horizontal - headerInset);
            var captionLeft = headerInset + LogicalToDeviceUnits(3);
            _fieldLabelInset = captionLeft;
            foreach (var label in details.Controls.OfType<LabelControl>().Where(label => details.GetColumn(label) == 0))
            {
                var margin = label.Margin;
                if (margin.Left != captionLeft)
                    label.Margin = new Padding(captionLeft, margin.Top, margin.Right, margin.Bottom);
            }
            var preferredLabel = _sectionEdits.Select(edit => edit.LabelWidth)
                .Concat(_additionalSections.Values.Prepend(details).SelectMany(rows => rows.Controls.OfType<LabelControl>()
                    .Where(label => rows.GetColumn(label) == 0 && rows.GetColumnSpan(label) == 1)
                    .Select(label => TextRenderer.MeasureText(label.Text, label.Font).Width + label.Margin.Right + LogicalToDeviceUnits(3))))
                .DefaultIfEmpty().Max();
            var labelLimit = Math.Max(1, Math.Min(LogicalToDeviceUnits(200), available * 45 / 100));
            var labelWidth = Math.Min(labelLimit, Math.Max(LogicalToDeviceUnits(132), preferredLabel + LogicalToDeviceUnits(10)));
            var mainLabelWidth = headerInset + labelWidth;
            if (details.ColumnStyles[0].Width != mainLabelWidth) details.ColumnStyles[0].Width = mainLabelWidth;
            var valueWidth = Math.Min(Math.Max(1, available - labelWidth), LogicalToDeviceUnits(440));
            foreach (var edit in _sectionEdits) edit.Align(labelWidth, valueWidth);
            foreach (var (item, rows) in _additionalSections)
            {
                var left = Math.Max(0, headerInset - sections.Left - item.ContentContainer.Left);
                var padding = new Padding(left, rows.Padding.Top, rows.Padding.Right, rows.Padding.Bottom);
                if (rows.Padding != padding) rows.Padding = padding;
                if (rows.ColumnStyles[0].Width != labelWidth) rows.ColumnStyles[0].Width = labelWidth;
            }
            if (_tagEditor is not null && _tagEditor.MaximumSize.Width != valueWidth)
                _tagEditor.MaximumSize = new Size(valueWidth, 0);
            if (oldColumnWidth != LabelColumnWidth || oldInset != _fieldLabelInset)
                FieldAlignmentChanged?.Invoke(this, EventArgs.Empty);
        }
        finally { _aligningFields = false; }
        UpdateSectionHeight();
    }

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
            var partner = CreateSectionRows();
            AddRecordRow(partner, "Name", Lines(owner.DisplayName,
                string.IsNullOrWhiteSpace(owner.Number) ? null : "Nummer " + owner.Number,
                owner.IsInactive ? "Inaktiv" : null, Communications(owner.Phones, owner.Emails.Select(email => email.OriginalValue).Append(owner.Email))));
            AddAccordionSection("Geschäftspartner", partner, expanded: true);
            foreach (var section in sections.Where(section => section.Tags is not null)) AddSection(section);
            var addresses = CreateSectionRows();
            if (owner.Addresses.IsEmpty) AddRecordRow(addresses, "", "Keine Anschriften hinterlegt.");
            foreach (var address in owner.Addresses) AddRecordRow(addresses, AddressTitle(address), FormatAddress(address));
            AddAccordionSection($"Anschriften ({owner.Addresses.Length})", addresses, expanded: !owner.Addresses.IsEmpty);
            var people = contacts.OrderByDescending(contact => contact.Key == selected.Key)
                .ThenBy(contact => contact.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var contactRows = CreateSectionRows();
            if (people.Length == 0) AddRecordRow(contactRows, "", "Keine Kontaktpersonen hinterlegt.");
            foreach (var contact in people)
            {
                if (sections.SingleOrDefault(section => section.ContactId == contact.Key.ExternalId) is { } editor)
                {
                    var title = new LabelControl { Text = editor.Caption, Anchor = AnchorStyles.Left };
                    title.Appearance.FontStyleDelta = FontStyle.Bold;
                    AddFullWidthRow(contactRows, title);
                    AddSectionEditor(contactRows, editor);
                    continue;
                }
                var heading = contact.Key == selected.Key ? "Kontakt im Gespräch" : "Kontaktperson";
                AddRecordRow(contactRows, heading, Lines(contact.DisplayName,
                    Communications(contact.Phones, contact.Emails.Select(email => email.OriginalValue).Append(contact.Email)),
                    Lines(contact.Addresses.Select(FormatAddress).ToArray())));
            }
            AddAccordionSection($"Kontaktpersonen ({people.Length})", contactRows, expanded: people.Length != 0);
            foreach (var section in sections.Where(section => section.ContactId is null && section.Tags is null)) AddSection(section);
        }
        finally { details.ResumeLayout(); }
        AlignFields();
    }

    private static void AddRecordRow(TableLayoutPanel target, string heading, string value)
    {
        if (value.Length == 0) return;
        var title = new LabelControl
        {
            Text = heading, AutoSizeMode = LabelAutoSizeMode.Vertical,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 5, 10, 5)
        };
        title.Appearance.FontStyleDelta = FontStyle.Bold;
        title.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        var body = new LabelControl
        {
            Text = value, AutoSizeMode = LabelAutoSizeMode.Vertical,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(3, 5, 3, 8)
        };
        body.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        var row = target.RowCount++;
        target.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        target.Controls.Add(title, 0, row);
        target.Controls.Add(body, 1, row);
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
