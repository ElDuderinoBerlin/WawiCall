#nullable disable
using DevExpress.XtraEditors;

namespace WawiCallPro.Plugin.Windows;

partial class PartyBusinessPage
{
    private void InitializeComponent()
    {
        layout = new TableLayoutPanel();
        statusLabel = new LabelControl();
        masterLabel = new LabelControl();
        detailLabel = new LabelControl();
        layout.SuspendLayout();
        SuspendLayout();
        layout.ColumnCount = 1;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowCount = 4;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.Dock = DockStyle.Fill;
        layout.Padding = new Padding(8);
        layout.Name = "layout";
        statusLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        statusLabel.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        statusLabel.AutoSizeMode = LabelAutoSizeMode.Vertical;
        statusLabel.Name = "statusLabel";
        statusLabel.Text = "Platzhalter für Fachdaten.";
        masterLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        masterLabel.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        masterLabel.AutoSizeMode = LabelAutoSizeMode.Vertical;
        masterLabel.Margin = new Padding(3, 6, 3, 3);
        masterLabel.Name = "masterLabel";
        masterLabel.Visible = false;
        detailLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        detailLabel.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        detailLabel.AutoSizeMode = LabelAutoSizeMode.Vertical;
        detailLabel.Margin = new Padding(3, 6, 3, 3);
        detailLabel.Name = "detailLabel";
        detailLabel.Visible = false;
        layout.Controls.Add(statusLabel, 0, 0);
        layout.Controls.Add(masterLabel, 0, 1);
        layout.Controls.Add(detailLabel, 0, 2);
        Controls.Add(layout);
        AutoScaleDimensions = new SizeF(7F, 14F);
        AutoScaleMode = AutoScaleMode.Font;
        Name = "PartyBusinessPage";
        Size = new Size(640, 320);
        layout.ResumeLayout(false);
        layout.PerformLayout();
        ResumeLayout(false);
    }

    private TableLayoutPanel layout;
    private LabelControl statusLabel;
    private LabelControl masterLabel;
    private LabelControl detailLabel;
}
