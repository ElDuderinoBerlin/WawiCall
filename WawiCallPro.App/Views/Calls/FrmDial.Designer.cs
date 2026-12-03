#nullable disable
namespace WawiCallPro.App.Views;

partial class FrmDial
{
    private System.ComponentModel.IContainer components;
    protected override void Dispose(bool disposing)
    {
        if (disposing) { DisposePage(); if (components != null) components.Dispose(); }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Required method for Designer support - do not modify
    /// the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        layout = new System.Windows.Forms.TableLayoutPanel();
        destinationLabel = new DevExpress.XtraEditors.LabelControl();
        destinationEdit = new DevExpress.XtraEditors.TextEdit();
        dialKeypad = new WawiCallPro.App.Views.DialKeypad();
        editActions = new System.Windows.Forms.TableLayoutPanel();
        plusButton = new DevExpress.XtraEditors.SimpleButton();
        eraseButton = new DevExpress.XtraEditors.SimpleButton();
        statusLabel = new DevExpress.XtraEditors.LabelControl();
        actions = new System.Windows.Forms.TableLayoutPanel();
        dialButton = new DevExpress.XtraEditors.SimpleButton();
        cancelButton = new DevExpress.XtraEditors.SimpleButton();
        shellLayout = new System.Windows.Forms.TableLayoutPanel();
        companyLayout = new System.Windows.Forms.TableLayoutPanel();
        companyLabel = new DevExpress.XtraEditors.LabelControl();
        companyEdit = new DevExpress.XtraEditors.LookUpEdit();
        dialTabs = new DevExpress.XtraTab.XtraTabControl();
        dialTab = new DevExpress.XtraTab.XtraTabPage();
        searchTab = new DevExpress.XtraTab.XtraTabPage();
        searchLayout = new System.Windows.Forms.TableLayoutPanel();
        searchGrid = new DevExpress.XtraGrid.GridControl();
        searchView = new DevExpress.XtraGrid.Views.Grid.GridView();
        nameColumn = new DevExpress.XtraGrid.Columns.GridColumn();
        phoneColumn = new DevExpress.XtraGrid.Columns.GridColumn();
        roleColumn = new DevExpress.XtraGrid.Columns.GridColumn();
        searchStatus = new DevExpress.XtraEditors.LabelControl();
        choosePhoneButton = new DevExpress.XtraEditors.SimpleButton();
        dtmfToggle = new DevExpress.XtraEditors.CheckButton();
        phoneSearchTimer = new System.Windows.Forms.Timer(components);
        layout.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)destinationEdit.Properties).BeginInit();
        editActions.SuspendLayout();
        actions.SuspendLayout();
        shellLayout.SuspendLayout();
        companyLayout.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)companyEdit.Properties).BeginInit();
        ((System.ComponentModel.ISupportInitialize)dialTabs).BeginInit();
        dialTabs.SuspendLayout();
        searchLayout.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)searchGrid).BeginInit();
        ((System.ComponentModel.ISupportInitialize)searchView).BeginInit();
        SuspendLayout();
        // 
        // layout
        // 
        layout.ColumnCount = 2;
        layout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
        layout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        layout.Controls.Add(destinationLabel, 0, 0);
        layout.Controls.Add(destinationEdit, 1, 0);
        layout.Controls.Add(dialKeypad, 1, 1);
        layout.Controls.Add(editActions, 1, 2);
        layout.Controls.Add(statusLabel, 0, 3);
        layout.Controls.Add(actions, 0, 4);
        layout.Dock = System.Windows.Forms.DockStyle.Fill;
        layout.Location = new System.Drawing.Point(0, 0);
        layout.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        layout.Name = "layout";
        layout.Padding = new System.Windows.Forms.Padding(10, 8, 10, 8);
        layout.RowCount = 5;
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        layout.Size = new System.Drawing.Size(783, 534);
        layout.TabIndex = 0;
        layout.SizeChanged += Layout_Changed;
        // 
        // destinationLabel
        // 
        destinationLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
        destinationLabel.Appearance.FontStyleDelta = System.Drawing.FontStyle.Bold;
        destinationLabel.Appearance.Options.UseFont = true;
        destinationLabel.Location = new System.Drawing.Point(20, 27);
        destinationLabel.Margin = new System.Windows.Forms.Padding(5, 4, 10, 4);
        destinationLabel.Name = "destinationLabel";
        destinationLabel.Size = new System.Drawing.Size(95, 19);
        destinationLabel.TabIndex = 0;
        destinationLabel.Text = "Rufnummer";
        // 
        // destinationEdit
        // 
        destinationEdit.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
        destinationEdit.Location = new System.Drawing.Point(135, 24);
        destinationEdit.Margin = new System.Windows.Forms.Padding(5, 4, 5, 4);
        destinationEdit.Name = "destinationEdit";
        destinationEdit.ToolTip = "Eine Rufnummer eingeben oder über die Kontaktauswahl übernehmen.";
        destinationEdit.Properties.MaxLength = 256;
        destinationEdit.Properties.NullValuePrompt = "Rufnummer oder SIP-Adresse";
        destinationEdit.Size = new System.Drawing.Size(628, 26);
        destinationEdit.TabIndex = 1;
        destinationEdit.EditValueChanged += Input_Changed;
        // 
        // dialKeypad
        // 
        dialKeypad.AutoSize = true;
        dialKeypad.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
        dialKeypad.Compact = true;
        dialKeypad.Dock = System.Windows.Forms.DockStyle.Fill;
        dialKeypad.Location = new System.Drawing.Point(131, 63);
        dialKeypad.Margin = new System.Windows.Forms.Padding(1, 5, 5, 5);
        dialKeypad.Name = "dialKeypad";
        dialKeypad.Size = new System.Drawing.Size(632, 288);
        dialKeypad.TabIndex = 2;
        // 
        // editActions
        // 
        editActions.Anchor = System.Windows.Forms.AnchorStyles.Left;
        editActions.AutoSize = true;
        editActions.ColumnCount = 2;
        editActions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
        editActions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
        editActions.Controls.Add(plusButton, 0, 0);
        editActions.Controls.Add(eraseButton, 1, 0);
        editActions.Location = new System.Drawing.Point(130, 356);
        editActions.Margin = new System.Windows.Forms.Padding(0);
        editActions.Name = "editActions";
        editActions.RowCount = 1;
        editActions.RowStyles.Add(new System.Windows.Forms.RowStyle());
        editActions.Size = new System.Drawing.Size(304, 54);
        editActions.TabIndex = 3;
        // 
        // plusButton
        // 
        plusButton.AccessibleName = "Plus für internationale Rufnummer";
        plusButton.ToolTip = "Ein Plus für eine internationale Rufnummer einfügen.";
        plusButton.Location = new System.Drawing.Point(4, 4);
        plusButton.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        plusButton.Name = "plusButton";
        plusButton.Size = new System.Drawing.Size(144, 46);
        plusButton.TabIndex = 0;
        plusButton.Text = "+";
        plusButton.Click += Plus_Click;
        // 
        // eraseButton
        // 
        eraseButton.Location = new System.Drawing.Point(156, 4);
        eraseButton.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        eraseButton.Name = "eraseButton";
        eraseButton.ToolTip = "Die letzte Stelle der eingegebenen Rufnummer löschen.";
        eraseButton.Size = new System.Drawing.Size(144, 46);
        eraseButton.TabIndex = 1;
        eraseButton.Text = "Korrigieren";
        eraseButton.Click += Erase_Click;
        // 
        // statusLabel
        // 
        statusLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
        statusLabel.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        layout.SetColumnSpan(statusLabel, 2);
        statusLabel.Location = new System.Drawing.Point(20, 424);
        statusLabel.Margin = new System.Windows.Forms.Padding(5, 14, 5, 14);
        statusLabel.Name = "statusLabel";
        statusLabel.Size = new System.Drawing.Size(743, 19);
        statusLabel.TabIndex = 4;
        statusLabel.Text = "Zuerst das SIP-Konto in den Einstellungen anmelden.";
        // 
        // actions
        // 
        actions.AutoSize = true;
        actions.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
        actions.ColumnCount = 3;
        layout.SetColumnSpan(actions, 2);
        actions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        actions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
        actions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
        actions.Controls.Add(dialButton, 1, 0);
        actions.Controls.Add(cancelButton, 2, 0);
        actions.Dock = System.Windows.Forms.DockStyle.Fill;
        actions.Location = new System.Drawing.Point(15, 462);
        actions.Margin = new System.Windows.Forms.Padding(0, 5, 0, 0);
        actions.Name = "actions";
        actions.RowCount = 1;
        actions.RowStyles.Add(new System.Windows.Forms.RowStyle());
        actions.Size = new System.Drawing.Size(753, 56);
        actions.TabIndex = 5;
        // 
        // dialButton
        // 
        dialButton.Anchor = System.Windows.Forms.AnchorStyles.Right;
        dialButton.Location = new System.Drawing.Point(450, 5);
        dialButton.Margin = new System.Windows.Forms.Padding(5, 5, 5, 5);
        dialButton.Name = "dialButton";
        dialButton.ToolTip = "Die eingegebene Rufnummer wählen.";
        dialButton.Padding = new System.Windows.Forms.Padding(15, 8, 15, 8);
        dialButton.Size = new System.Drawing.Size(144, 46);
        dialButton.TabIndex = 2;
        dialButton.Text = "Anrufen";
        dialButton.Click += Dial_Click;
        // 
        // cancelButton
        // 
        cancelButton.Anchor = System.Windows.Forms.AnchorStyles.Right;
        cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
        cancelButton.Location = new System.Drawing.Point(604, 5);
        cancelButton.Margin = new System.Windows.Forms.Padding(5, 5, 5, 5);
        cancelButton.Name = "cancelButton";
        cancelButton.ToolTip = "Den Wähldialog schließen.";
        cancelButton.Padding = new System.Windows.Forms.Padding(15, 8, 15, 8);
        cancelButton.Size = new System.Drawing.Size(144, 46);
        cancelButton.TabIndex = 3;
        cancelButton.Text = "Abbrechen";
        cancelButton.Click += Cancel_Click;
        // 
        // shellLayout
        // 
        shellLayout.ColumnCount = 1;
        shellLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        shellLayout.Controls.Add(companyLayout, 0, 1);
        shellLayout.Controls.Add(dialTabs, 0, 2);
        shellLayout.Controls.Add(dtmfToggle, 0, 0);
        shellLayout.Dock = System.Windows.Forms.DockStyle.Fill;
        shellLayout.Location = new System.Drawing.Point(0, 0);
        shellLayout.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        shellLayout.Name = "shellLayout";
        shellLayout.RowCount = 3;
        shellLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        shellLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        shellLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        shellLayout.Size = new System.Drawing.Size(793, 695);
        shellLayout.TabIndex = 0;
        // 
        // companyLayout
        // 
        companyLayout.AutoSize = true;
        companyLayout.ColumnCount = 2;
        companyLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
        companyLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        companyLayout.Controls.Add(companyLabel, 0, 0);
        companyLayout.Controls.Add(companyEdit, 1, 0);
        companyLayout.Dock = System.Windows.Forms.DockStyle.Top;
        companyLayout.Location = new System.Drawing.Point(4, 62);
        companyLayout.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        companyLayout.Name = "companyLayout";
        companyLayout.Padding = new System.Windows.Forms.Padding(10, 3, 10, 3);
        companyLayout.RowCount = 1;
        companyLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        companyLayout.Size = new System.Drawing.Size(785, 52);
        companyLayout.TabIndex = 0;
        // 
        // companyLabel
        // 
        companyLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
        companyLabel.Appearance.FontStyleDelta = System.Drawing.FontStyle.Bold;
        companyLabel.Appearance.Options.UseFont = true;
        companyLabel.Location = new System.Drawing.Point(20, 16);
        companyLabel.Margin = new System.Windows.Forms.Padding(5, 4, 10, 4);
        companyLabel.Name = "companyLabel";
        companyLabel.Size = new System.Drawing.Size(71, 19);
        companyLabel.TabIndex = 0;
        companyLabel.Text = "Mandant";
        // 
        // companyEdit
        // 
        companyEdit.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
        companyEdit.Location = new System.Drawing.Point(111, 13);
        companyEdit.Margin = new System.Windows.Forms.Padding(5, 4, 5, 4);
        companyEdit.Name = "companyEdit";
        companyEdit.ToolTip = "Den Mandanten für die Kontaktsuche und den Anruf auswählen.";
        companyEdit.Properties.Buttons.AddRange(new DevExpress.XtraEditors.Controls.EditorButton[] { new DevExpress.XtraEditors.Controls.EditorButton(DevExpress.XtraEditors.Controls.ButtonPredefines.Combo) });
        companyEdit.Properties.Columns.AddRange(new DevExpress.XtraEditors.Controls.LookUpColumnInfo[] { new DevExpress.XtraEditors.Controls.LookUpColumnInfo("DisplayName", "Mandant", 26, DevExpress.Utils.FormatType.None, "", true, DevExpress.Utils.HorzAlignment.Default, DevExpress.Data.ColumnSortOrder.None, DevExpress.Utils.DefaultBoolean.Default) });
        companyEdit.Properties.DisplayMember = "DisplayName";
        companyEdit.Properties.NullText = "Mandant auswählen";
        companyEdit.Properties.SearchMode = DevExpress.XtraEditors.Controls.SearchMode.OnlyInPopup;
        companyEdit.Properties.TextEditStyle = DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor;
        companyEdit.Properties.ShowFooter = false;
        companyEdit.Properties.ShowHeader = false;
        companyEdit.Properties.UseDropDownRowsAsMaxCount = true;
        companyEdit.Properties.ValueMember = "Key";
        companyEdit.Size = new System.Drawing.Size(654, 26);
        companyEdit.TabIndex = 0;
        companyEdit.EditValueChanged += Input_Changed;
        // 
        // dialTabs
        // 
        dialTabs.Dock = System.Windows.Forms.DockStyle.Fill;
        dialTabs.Location = new System.Drawing.Point(4, 122);
        dialTabs.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        dialTabs.Name = "dialTabs";
        dialTabs.SelectedTabPage = dialTab;
        dialTabs.Size = new System.Drawing.Size(785, 569);
        dialTabs.TabIndex = 1;
        dialTabs.TabPages.AddRange(new DevExpress.XtraTab.XtraTabPage[] { dialTab, searchTab });
        dialTabs.SelectedPageChanged += DialTab_Changed;
        // 
        // dialTab
        // 
        dialTab.Controls.Add(layout);
        dialTab.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        dialTab.Name = "dialTab";
        dialTab.Size = new System.Drawing.Size(783, 534);
        dialTab.Text = "Wählen";
        // 
        // searchTab
        // 
        searchTab.Controls.Add(searchLayout);
        searchTab.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        searchTab.Name = "searchTab";
        searchTab.Size = new System.Drawing.Size(373, 166);
        searchTab.Text = "Suche";
        // 
        // searchLayout
        // 
        searchLayout.ColumnCount = 2;
        searchLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        searchLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
        searchLayout.Controls.Add(searchGrid, 0, 0);
        searchLayout.Controls.Add(searchStatus, 0, 1);
        searchLayout.Controls.Add(choosePhoneButton, 1, 1);
        searchLayout.Dock = System.Windows.Forms.DockStyle.Fill;
        searchLayout.Location = new System.Drawing.Point(0, 0);
        searchLayout.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        searchLayout.Name = "searchLayout";
        searchLayout.Padding = new System.Windows.Forms.Padding(13, 14, 13, 14);
        searchLayout.RowCount = 2;
        searchLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        searchLayout.RowStyles.Add(new System.Windows.Forms.RowStyle());
        searchLayout.Size = new System.Drawing.Size(373, 166);
        searchLayout.TabIndex = 0;
        // 
        // searchGrid
        // 
        searchLayout.SetColumnSpan(searchGrid, 2);
        searchGrid.Dock = System.Windows.Forms.DockStyle.Fill;
        searchGrid.EmbeddedNavigator.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        searchGrid.Location = new System.Drawing.Point(17, 18);
        searchGrid.MainView = searchView;
        searchGrid.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        searchGrid.Name = "searchGrid";
        searchGrid.Size = new System.Drawing.Size(339, 65);
        searchGrid.TabIndex = 0;
        searchGrid.ViewCollection.AddRange(new DevExpress.XtraGrid.Views.Base.BaseView[] { searchView });
        // 
        // searchView
        // 
        searchView.Columns.AddRange(new DevExpress.XtraGrid.Columns.GridColumn[] { nameColumn, phoneColumn, roleColumn });
        searchView.DetailHeight = 475;
        searchView.GridControl = searchGrid;
        searchView.Name = "searchView";
        searchView.OptionsBehavior.Editable = false;
        searchView.OptionsCustomization.AllowFilter = false;
        searchView.OptionsEditForm.PopupEditFormWidth = 1029;
        searchView.OptionsFind.AlwaysVisible = true;
        searchView.OptionsFind.Behavior = DevExpress.XtraEditors.FindPanelBehavior.Filter;
        searchView.OptionsFind.FindDelay = 250;
        searchView.OptionsFind.FindMode = DevExpress.XtraEditors.FindMode.Always;
        searchView.OptionsFind.FindNullPrompt = "Telefonnummer oder Name suchen";
        searchView.OptionsFind.HighlightFindResults = false;
        searchView.OptionsFind.ShowFindButton = false;
        searchView.OptionsFind.ShowSearchNavButtons = false;
        searchView.OptionsView.ShowGroupPanel = false;
        searchView.FocusedRowChanged += SearchView_FocusedRowChanged;
        searchView.CustomRowFilter += SearchView_CustomRowFilter;
        searchView.DoubleClick += SearchView_DoubleClick;
        // 
        // nameColumn
        // 
        nameColumn.Caption = "Name";
        nameColumn.FieldName = "Name";
        nameColumn.MinWidth = 26;
        nameColumn.Name = "nameColumn";
        nameColumn.Visible = true;
        nameColumn.VisibleIndex = 0;
        nameColumn.Width = 96;
        // 
        // phoneColumn
        // 
        phoneColumn.Caption = "Rufnummer";
        phoneColumn.FieldName = "Number";
        phoneColumn.MinWidth = 26;
        phoneColumn.Name = "phoneColumn";
        phoneColumn.Visible = true;
        phoneColumn.VisibleIndex = 1;
        phoneColumn.Width = 96;
        // 
        // roleColumn
        // 
        roleColumn.Caption = "Art";
        roleColumn.FieldName = "Role";
        roleColumn.MinWidth = 26;
        roleColumn.Name = "roleColumn";
        roleColumn.Visible = true;
        roleColumn.VisibleIndex = 2;
        roleColumn.Width = 96;
        // 
        // searchStatus
        // 
        searchStatus.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
        searchStatus.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        searchStatus.Location = new System.Drawing.Point(17, 91);
        searchStatus.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        searchStatus.Name = "searchStatus";
        searchStatus.Size = new System.Drawing.Size(187, 57);
        searchStatus.TabIndex = 1;
        searchStatus.Text = "Mandant auswählen und eine Telefonnummer eingeben.";
        // 
        // choosePhoneButton
        // 
        choosePhoneButton.Enabled = false;
        choosePhoneButton.Location = new System.Drawing.Point(212, 91);
        choosePhoneButton.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        choosePhoneButton.Name = "choosePhoneButton";
        choosePhoneButton.ToolTip = "Eine Rufnummer aus den Kontaktdaten auswählen.";
        choosePhoneButton.Size = new System.Drawing.Size(144, 46);
        choosePhoneButton.TabIndex = 2;
        choosePhoneButton.Text = "Nummer übernehmen";
        choosePhoneButton.Click += ChoosePhone_Click;
        // 
        // dtmfToggle
        // 
        dtmfToggle.Anchor = System.Windows.Forms.AnchorStyles.Left;
        dtmfToggle.Location = new System.Drawing.Point(15, 8);
        dtmfToggle.Margin = new System.Windows.Forms.Padding(10, 4, 4, 2);
        dtmfToggle.Name = "dtmfToggle";
        dtmfToggle.Size = new System.Drawing.Size(144, 46);
        dtmfToggle.TabIndex = 2;
        dtmfToggle.Text = "Tonwahl aus";
        dtmfToggle.ToolTip = "Im verbundenen Gespräch Ziffern an die Gegenstelle senden";
        dtmfToggle.CheckedChanged += DtmfMode_Changed;
        // 
        // phoneSearchTimer
        // 
        phoneSearchTimer.Interval = 200;
        phoneSearchTimer.Tick += PhoneSearchTimer_Tick;
        // 
        // FrmDial
        // 
        AutoScaleDimensions = new System.Drawing.SizeF(9F, 19F);
        AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
        CancelButton = cancelButton;
        ClientSize = new System.Drawing.Size(530, 475);
        Controls.Add(shellLayout);
        Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
        Text = "WawiCallPro – Anrufen";
        FormClosing += Dial_FormClosing;
        Load += Dial_Load;
        Shown += Layout_Changed;
        DpiChanged += Layout_Changed;
        FontChanged += Layout_Changed;
        SizeChanged += Layout_Changed;
        layout.ResumeLayout(false);
        layout.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)destinationEdit.Properties).EndInit();
        editActions.ResumeLayout(false);
        actions.ResumeLayout(false);
        shellLayout.ResumeLayout(false);
        shellLayout.PerformLayout();
        companyLayout.ResumeLayout(false);
        companyLayout.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)companyEdit.Properties).EndInit();
        ((System.ComponentModel.ISupportInitialize)dialTabs).EndInit();
        dialTabs.ResumeLayout(false);
        searchLayout.ResumeLayout(false);
        searchLayout.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)searchGrid).EndInit();
        ((System.ComponentModel.ISupportInitialize)searchView).EndInit();
        ResumeLayout(false);
    }
    private System.Windows.Forms.TableLayoutPanel shellLayout;
    private System.Windows.Forms.TableLayoutPanel companyLayout;
    private DevExpress.XtraTab.XtraTabControl dialTabs;
    private DevExpress.XtraTab.XtraTabPage dialTab;
    private DevExpress.XtraTab.XtraTabPage searchTab;
    private System.Windows.Forms.TableLayoutPanel searchLayout;
    private DevExpress.XtraGrid.GridControl searchGrid;
    private DevExpress.XtraGrid.Views.Grid.GridView searchView;
    private DevExpress.XtraGrid.Columns.GridColumn nameColumn;
    private DevExpress.XtraGrid.Columns.GridColumn phoneColumn;
    private DevExpress.XtraGrid.Columns.GridColumn roleColumn;
    private DevExpress.XtraEditors.LabelControl searchStatus;
    private DevExpress.XtraEditors.SimpleButton choosePhoneButton;
    private System.Windows.Forms.Timer phoneSearchTimer;
    private DevExpress.XtraEditors.CheckButton dtmfToggle;
    private System.Windows.Forms.TableLayoutPanel layout;
    private System.Windows.Forms.TableLayoutPanel actions;
    private DevExpress.XtraEditors.LabelControl companyLabel;
    private DevExpress.XtraEditors.LabelControl destinationLabel;
    private DevExpress.XtraEditors.LookUpEdit companyEdit;
    private DevExpress.XtraEditors.TextEdit destinationEdit;
    private WawiCallPro.App.Views.DialKeypad dialKeypad;
    private System.Windows.Forms.TableLayoutPanel editActions;
    private DevExpress.XtraEditors.SimpleButton plusButton;
    private DevExpress.XtraEditors.SimpleButton eraseButton;
    private DevExpress.XtraEditors.LabelControl statusLabel;
    private DevExpress.XtraEditors.SimpleButton dialButton;
    private DevExpress.XtraEditors.SimpleButton cancelButton;
}
