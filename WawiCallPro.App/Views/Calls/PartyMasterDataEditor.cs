using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.App.Views;

public sealed partial class PartyMasterDataEditor : XtraUserControl
{
    internal event EventHandler? SaveRequested;
    internal event EventHandler? CancelRequested;
    internal PartyMasterData? Original { get; private set; }

    public PartyMasterDataEditor()
    {
        InitializeComponent();
        Hosting.UiButtonSizing.Attach(this);
    }

    private PartyMasterFields ReadDraft() => new(companyEdit.Text.Trim(), firstNameEdit.Text.Trim(), lastNameEdit.Text.Trim(),
        streetEdit.Text.Trim(), postalCodeEdit.Text.Trim(), cityEdit.Text.Trim(), telephoneEdit.Text.Trim(), emailEdit.Text.Trim());
    internal bool IsBusy { get; private set; }
    internal bool HasUnsavedChanges => IsBusy || Original is { } original && ReadDraft() != original.Fields;

    internal void Bind(PartyMasterData data)
    {
        Original = data;
        numberValue.Text = data.Party.Number ?? "–";
        var fields = data.Fields;
        companyEdit.Text = fields.Company;
        firstNameEdit.Text = fields.FirstName;
        lastNameEdit.Text = fields.LastName;
        streetEdit.Text = fields.Street;
        postalCodeEdit.Text = fields.PostalCode;
        cityEdit.Text = fields.City;
        telephoneEdit.Text = fields.Telephone;
        emailEdit.Text = fields.Email;
        status.Text = "";
        SetBusy(false);
    }

    internal bool TryGetChanges(out PartyMasterFields changes)
    {
        changes = ReadDraft();
        if (Original is null || IsBusy || changes == Original.Fields) return false;
        if (new[] { changes.Company, changes.FirstName, changes.LastName, changes.Street, changes.PostalCode, changes.City, changes.Telephone, changes.Email }.Any(value => value.Any(char.IsControl)))
        {
            status.Text = "Die Stammdaten dürfen keine Steuerzeichen enthalten.";
            return false;
        }
        return true;
    }

    internal void SetBusy(bool busy)
    {
        IsBusy = busy;
        fieldsPanel.Enabled = !busy;
        cancelButton.Enabled = !busy;
        saveButton.Enabled = !busy && Original is { } original && ReadDraft() != original.Fields;
    }

    internal void ShowStatus(string message) => status.Text = message;
    internal int GetContentHeight(int width)
    {
        var proposed = new Size(width, 0);
        return fieldsPanel.GetPreferredSize(proposed).Height + fieldScroll.Margin.Vertical
            + actionsPanel.GetPreferredSize(proposed).Height + actionsPanel.Margin.Vertical
            + status.GetPreferredSize(proposed).Height + status.Margin.Vertical + editorLayout.Padding.Vertical;
    }
    internal void FocusFirstField() => companyEdit.Focus();
    private void Editor_Changed(object? sender, EventArgs e) =>
        saveButton.Enabled = !IsBusy && Original is { } original && ReadDraft() != original.Fields;
    private void Save_Click(object? sender, EventArgs e) => SaveRequested?.Invoke(this, EventArgs.Empty);
    private void Cancel_Click(object? sender, EventArgs e) => CancelRequested?.Invoke(this, EventArgs.Empty);
}
