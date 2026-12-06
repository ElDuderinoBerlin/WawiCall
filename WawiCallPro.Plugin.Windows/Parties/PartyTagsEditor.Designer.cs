#nullable disable
namespace WawiCallPro.Plugin.Windows;

partial class PartyTagsEditor
{
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        layout = new TableLayoutPanel();
        tagsEdit = new DevExpress.XtraEditors.TokenEdit();
        nameEdit = new DevExpress.XtraEditors.TextEdit();
        colorEdit = new DevExpress.XtraEditors.ImageComboBoxEdit();
        colorImages = new DevExpress.Utils.SvgImageCollection(components);
        createButton = new DevExpress.XtraEditors.SimpleButton();
        saveButton = new DevExpress.XtraEditors.SimpleButton();
        cancelButton = new DevExpress.XtraEditors.SimpleButton();
        statusLabel = new DevExpress.XtraEditors.LabelControl();
        actions = new TableLayoutPanel();
        SuspendLayout();
        layout.AutoSize = true;
        layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        layout.Dock = DockStyle.Top;
        layout.ColumnCount = 3;
        layout.RowCount = 4;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        tagsEdit.Name = "tagsEdit";
        tagsEdit.AccessibleName = "Zugeordnete Tags";
        tagsEdit.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        tagsEdit.Properties.AutoHeightMode = DevExpress.XtraEditors.TokenEditAutoHeightMode.Expand;
        tagsEdit.Properties.BorderStyle = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder;
        tagsEdit.Properties.EditMode = DevExpress.XtraEditors.TokenEditMode.TokenList;
        tagsEdit.Properties.EditValueType = DevExpress.XtraEditors.TokenEditValueType.List;
        tagsEdit.Properties.NullText = "Tags auswählen";
        tagsEdit.Properties.ShowDropDown = true;
        tagsEdit.Properties.ShowDropDownOnClick = DevExpress.Utils.DefaultBoolean.True;
        tagsEdit.Properties.ShowTokenGlyph = true;
        tagsEdit.Properties.DeleteTokenOnGlyphClick = DevExpress.Utils.DefaultBoolean.True;
        tagsEdit.Properties.TokenGlyphLocation = DevExpress.XtraEditors.TokenEditGlyphLocation.Right;
        tagsEdit.CustomDrawTokenBackground += Tags_CustomDrawTokenBackground;
        tagsEdit.SelectedItemsChanged += Editor_Changed;
        nameEdit.Name = "nameEdit";
        nameEdit.AccessibleName = "Name des neuen Tags";
        nameEdit.Properties.NullValuePrompt = "Neuer Tag";
        nameEdit.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        nameEdit.EditValueChanged += Editor_Changed;
        colorEdit.Name = "colorEdit";
        colorEdit.AccessibleName = "Farbe des neuen Tags";
        colorEdit.ToolTip = "Farbe aus der Lexware-Palette für den neuen Tag auswählen.";
        colorEdit.Anchor = AnchorStyles.Left;
        colorEdit.MinimumSize = new Size(112, 0);
        colorEdit.Properties.TextEditStyle = DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor;
        colorEdit.Properties.SmallImages = colorImages;
        colorEdit.Properties.SvgImageColorizationMode = DevExpress.Utils.SvgImageColorizationMode.None;
        colorEdit.EditValueChanged += Editor_Changed;
        createButton.Text = "Tag anlegen";
        createButton.Name = "createButton";
        createButton.AutoSize = true;
        createButton.Padding = new Padding(12, 0, 12, 0);
        createButton.Anchor = AnchorStyles.Left;
        createButton.Enabled = false;
        createButton.Click += Create_Click;
        actions.ColumnCount = 2;
        actions.AutoSize = true;
        actions.Anchor = AnchorStyles.Left;
        actions.Margin = Padding.Empty;
        saveButton.Text = "Speichern";
        saveButton.Name = "saveButton";
        saveButton.AutoSize = true;
        saveButton.Padding = new Padding(12, 0, 12, 0);
        saveButton.Visible = false;
        saveButton.Click += Save_Click;
        cancelButton.Text = "Abbrechen";
        cancelButton.Name = "cancelButton";
        cancelButton.AutoSize = true;
        cancelButton.Padding = new Padding(12, 0, 12, 0);
        cancelButton.Visible = false;
        cancelButton.Click += Cancel_Click;
        actions.Controls.Add(saveButton, 0, 0);
        actions.Controls.Add(cancelButton, 1, 0);
        statusLabel.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        statusLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        layout.Controls.Add(tagsEdit, 0, 0);
        layout.SetColumnSpan(tagsEdit, 3);
        layout.Controls.Add(nameEdit, 0, 1);
        layout.Controls.Add(colorEdit, 1, 1);
        layout.Controls.Add(createButton, 2, 1);
        layout.Controls.Add(actions, 0, 2);
        layout.SetColumnSpan(actions, 3);
        layout.Controls.Add(statusLabel, 0, 3);
        layout.SetColumnSpan(statusLabel, 3);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Controls.Add(layout);
        Name = "PartyTagsEditor";
        ResumeLayout(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private System.ComponentModel.IContainer components;
    private TableLayoutPanel layout;
    private TableLayoutPanel actions;
    private DevExpress.XtraEditors.TokenEdit tagsEdit;
    private DevExpress.XtraEditors.TextEdit nameEdit;
    private DevExpress.XtraEditors.ImageComboBoxEdit colorEdit;
    private DevExpress.Utils.SvgImageCollection colorImages;
    private DevExpress.XtraEditors.SimpleButton createButton;
    private DevExpress.XtraEditors.SimpleButton saveButton;
    private DevExpress.XtraEditors.SimpleButton cancelButton;
    private DevExpress.XtraEditors.LabelControl statusLabel;
}
