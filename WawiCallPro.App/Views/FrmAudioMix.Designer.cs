#nullable disable
namespace WawiCallPro.App.Views;

partial class FrmAudioMix
{
    protected override void Dispose(bool disposing)
    {
        if (disposing) CancelMix();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        layout = new System.Windows.Forms.TableLayoutPanel();
        filesActions = new System.Windows.Forms.TableLayoutPanel();
        actions = new System.Windows.Forms.TableLayoutPanel();
        sources = new DevExpress.XtraEditors.ListBoxControl();
        sourceLabel = new DevExpress.XtraEditors.LabelControl();
        targetLabel = new DevExpress.XtraEditors.LabelControl();
        formatLabel = new DevExpress.XtraEditors.LabelControl();
        status = new DevExpress.XtraEditors.LabelControl();
        target = new DevExpress.XtraEditors.TextEdit();
        format = new DevExpress.XtraEditors.ComboBoxEdit();
        add = new DevExpress.XtraEditors.SimpleButton();
        remove = new DevExpress.XtraEditors.SimpleButton();
        browse = new DevExpress.XtraEditors.SimpleButton();
        mix = new DevExpress.XtraEditors.SimpleButton();
        cancel = new DevExpress.XtraEditors.SimpleButton();
        close = new DevExpress.XtraEditors.SimpleButton();
        SuspendLayout();
        layout.SuspendLayout();
        layout.Dock = System.Windows.Forms.DockStyle.Fill;
        layout.Padding = new System.Windows.Forms.Padding(9);
        layout.ColumnCount = 3;
        layout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.RowCount = 7;
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));

        sourceLabel.Text = "Quelldateien";
        sourceLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
        layout.Controls.Add(sourceLabel, 0, 0);
        sources.Name = "sources";
        sources.Dock = System.Windows.Forms.DockStyle.Fill;
        sources.AccessibleName = "Audiodateien für den Mix";
        sources.SelectionMode = System.Windows.Forms.SelectionMode.MultiExtended;
        sources.HorizontalScrollbar = true;
        sources.ShowToolTipForTrimmedText = DevExpress.Utils.DefaultBoolean.True;
        sources.TabIndex = 0;
        sources.SelectedIndexChanged += Selection_Changed;
        layout.Controls.Add(sources, 0, 1);
        layout.SetColumnSpan(sources, 3);

        filesActions.AutoSize = true;
        filesActions.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
        filesActions.Anchor = System.Windows.Forms.AnchorStyles.Left;
        filesActions.ColumnCount = 2;
        filesActions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        filesActions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        filesActions.RowCount = 1;
        filesActions.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        filesActions.Margin = new System.Windows.Forms.Padding(0);
        filesActions.TabIndex = 1;
        add.Text = "Dateien hinzufügen";
        add.ToolTip = "Eine oder mehrere Audiodateien zum Mix hinzufügen.";
        add.Anchor = System.Windows.Forms.AnchorStyles.Left;
        add.TabIndex = 0;
        add.Click += Add_Click;
        remove.Text = "Auswahl entfernen";
        remove.ToolTip = "Die markierten Dateien aus der Mischung entfernen.";
        remove.Anchor = System.Windows.Forms.AnchorStyles.Left;
        remove.TabIndex = 1;
        remove.Click += Remove_Click;
        filesActions.Controls.Add(add, 0, 0);
        filesActions.Controls.Add(remove, 1, 0);
        layout.Controls.Add(filesActions, 0, 2);
        layout.SetColumnSpan(filesActions, 3);

        formatLabel.Text = "Zielformat";
        formatLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
        format.Name = "format";
        format.ToolTip = "Das Audioformat der gemischten Aufnahme wählen.";
        format.Anchor = System.Windows.Forms.AnchorStyles.Left;
        format.Size = new System.Drawing.Size(100, 20);
        format.MinimumSize = new System.Drawing.Size(100, 0);
        format.TabIndex = 2;
        format.Properties.TextEditStyle = DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor;
        format.Properties.Items.AddRange(new object[] { "WAV", "MP3", "WMA" });
        format.SelectedIndexChanged += Format_Changed;
        layout.Controls.Add(formatLabel, 0, 3);
        layout.Controls.Add(format, 1, 3);
        targetLabel.Text = "Zieldatei";
        targetLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
        target.Name = "target";
        target.ToolTip = "Pfad der Datei, in der die gemischte Aufnahme gespeichert wird.";
        target.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        target.TabIndex = 3;
        target.EditValueChanged += Target_Changed;
        browse.Text = "Durchsuchen";
        browse.ToolTip = "Einen Speicherort für die gemischte Aufnahme auswählen.";
        browse.Click += Browse_Click;
        browse.Anchor = System.Windows.Forms.AnchorStyles.Left;
        browse.TabIndex = 4;
        layout.Controls.Add(targetLabel, 0, 4);
        layout.Controls.Add(target, 1, 4);
        layout.Controls.Add(browse, 2, 4);

        status.Name = "status";
        status.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        status.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        layout.Controls.Add(status, 0, 5);
        layout.SetColumnSpan(status, 3);
        actions.AutoSize = true;
        actions.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
        actions.Anchor = System.Windows.Forms.AnchorStyles.Right;
        actions.Margin = new System.Windows.Forms.Padding(0);
        actions.TabIndex = 5;
        actions.ColumnCount = 3;
        actions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        actions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        actions.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        actions.RowCount = 1;
        actions.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        mix.Name = "mix";
        mix.ToolTip = "Die ausgewählten Audiodateien zu einer Datei zusammenmischen.";
        mix.Text = "Mischen und speichern";
        mix.TabIndex = 0;
        mix.Click += Mix_Click;
        cancel.Text = "Abbrechen";
        cancel.ToolTip = "Den laufenden Audiomix abbrechen.";
        cancel.TabIndex = 1;
        cancel.Click += Cancel_Click;
        close.Text = "Schließen";
        close.TabIndex = 2;
        close.Click += Close_Click;
        actions.Controls.Add(mix, 0, 0);
        actions.Controls.Add(cancel, 1, 0);
        actions.Controls.Add(close, 2, 0);
        layout.Controls.Add(actions, 0, 6);
        layout.SetColumnSpan(actions, 3);

        AutoScaleDimensions = new System.Drawing.SizeF(7F, 14F);
        AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
        ClientSize = new System.Drawing.Size(740, 420);
        Controls.Add(layout);
        MinimizeBox = false;
        Name = "FrmAudioMix";
        StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
        Text = "Audiodateien mischen";
        FormClosing += AudioMix_FormClosing;
        layout.ResumeLayout(false);
        ResumeLayout(false);
    }

    private System.Windows.Forms.TableLayoutPanel layout, filesActions, actions;
    private DevExpress.XtraEditors.ListBoxControl sources;
    private DevExpress.XtraEditors.LabelControl sourceLabel, targetLabel, formatLabel, status;
    private DevExpress.XtraEditors.TextEdit target;
    private DevExpress.XtraEditors.ComboBoxEdit format;
    private DevExpress.XtraEditors.SimpleButton add, remove, browse, mix, cancel, close;
}
