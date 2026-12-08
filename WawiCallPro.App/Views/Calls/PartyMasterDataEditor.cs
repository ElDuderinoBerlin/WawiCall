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
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        fieldsPanel.SizeChanged += FieldColumns_Changed;
        DpiChangedAfterParent += FieldColumns_Changed;
        FontChanged += FieldColumns_Changed;
        saveButton.SizeChanged += ActionSize_Changed;
        cancelButton.SizeChanged += ActionSize_Changed;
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
        UpdateEditorActions();
    }

    internal void ShowStatus(string message) => status.Text = message;
    internal void Clear() => Original = null;
    private int _recordLabelWidth;

    internal void AlignWithRecordFields(Point label, Point value)
    {
        var left = fieldsPanel.PointToClient(label).X;
        var column = fieldsPanel.PointToClient(value).X - fieldsPanel.Padding.Left - emailEdit.Margin.Left;
        AlignLabelInset(Math.Max(0, left - fieldsPanel.Padding.Left - LogicalToDeviceUnits(3)));
        AlignWithRecord(Math.Max(0, column));
    }

    internal void AlignLabelInset(int inset)
    {
        foreach (var label in fieldsPanel.Controls.OfType<LabelControl>().Where(label => fieldsPanel.GetColumn(label) == 0))
        {
            var margin = label.Margin;
            var left = LogicalToDeviceUnits(3) + inset;
            if (margin.Left != left) label.Margin = new Padding(left, margin.Top, margin.Right, margin.Bottom);
        }
    }

    internal void AlignWithRecord(int labelWidth)
    {
        if (_recordLabelWidth == labelWidth) return;
        _recordLabelWidth = labelWidth;
        FieldColumns_Changed(this, EventArgs.Empty);
    }

    private void FieldColumns_Changed(object? sender, EventArgs e)
    {
        var labelWidth = fieldsPanel.Controls.OfType<LabelControl>().Where(label => fieldsPanel.GetColumn(label) == 0)
            .Max(label => label.GetPreferredSize(Size.Empty).Width + label.Margin.Horizontal);
        labelWidth = _recordLabelWidth > 0 ? _recordLabelWidth : Math.Max(LogicalToDeviceUnits(132), labelWidth + LogicalToDeviceUnits(10));
        var valueWidth = Math.Min(Math.Max(1, fieldsPanel.Width - labelWidth), LogicalToDeviceUnits(440));
        if (fieldsPanel.ColumnStyles[0].Width != labelWidth || fieldsPanel.ColumnStyles[1].Width != valueWidth)
        {
            fieldsPanel.SuspendLayout();
            fieldsPanel.ColumnStyles[0].Width = labelWidth;
            fieldsPanel.ColumnStyles[1].Width = valueWidth;
            fieldsPanel.ResumeLayout();
        }
        ActionSize_Changed(this, EventArgs.Empty);
    }

    private void ActionSize_Changed(object? sender, EventArgs e)
    {
        var combined = saveButton.Width + saveButton.Margin.Horizontal + cancelButton.Width + cancelButton.Margin.Horizontal;
        var wrap = combined > fieldsPanel.ColumnStyles[1].Width;
        var position = wrap ? new TableLayoutPanelCellPosition(0, 1) : new TableLayoutPanelCellPosition(1, 0);
        if (actionsPanel.GetCellPosition(cancelButton) == position) return;
        actionsPanel.SuspendLayout();
        if (wrap) actionsPanel.RowCount = 2;
        actionsPanel.SetCellPosition(cancelButton, position);
        if (!wrap) actionsPanel.RowCount = 1;
        actionsPanel.ResumeLayout();
    }

    private void Editor_Changed(object? sender, EventArgs e) => UpdateEditorActions();

    private void UpdateEditorActions()
    {
        var dirty = Original is { } original && ReadDraft() != original.Fields;
        saveButton.Visible = cancelButton.Visible = IsBusy || dirty;
        saveButton.Enabled = cancelButton.Enabled = !IsBusy && dirty;
    }
    private void Save_Click(object? sender, EventArgs e) => SaveRequested?.Invoke(this, EventArgs.Empty);
    private void Cancel_Click(object? sender, EventArgs e) => CancelRequested?.Invoke(this, EventArgs.Empty);
}
