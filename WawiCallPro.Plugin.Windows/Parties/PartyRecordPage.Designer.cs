#nullable disable
namespace WawiCallPro.Plugin.Windows;

partial class PartyRecordPage
{
    private System.ComponentModel.IContainer components;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { StopEditing(); if (components != null) components.Dispose(); }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        scroll = new DevExpress.XtraEditors.XtraScrollableControl();
        details = new TableLayoutPanel();
        pageLayout = new TableLayoutPanel();
        additionalSwitch = new DevExpress.XtraEditors.ToggleSwitch();
        SuspendLayout();
        scroll.Dock = DockStyle.Fill;
        scroll.AutoScroll = true;
        scroll.Controls.Add(details);
        details.AutoSize = true;
        details.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        details.ColumnCount = 2;
        details.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        details.Dock = DockStyle.Top;
        details.Padding = new Padding(4);
        pageLayout.Dock = DockStyle.Fill;
        pageLayout.ColumnCount = 1;
        pageLayout.RowCount = 2;
        pageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pageLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        pageLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        additionalSwitch.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        additionalSwitch.Properties.OffText = "Weitere Daten";
        additionalSwitch.Properties.OnText = "Weitere Daten";
        additionalSwitch.AccessibleName = "Weitere Daten";
        additionalSwitch.Visible = false;
        additionalSwitch.Toggled += AdditionalSwitch_Toggled;
        pageLayout.Controls.Add(additionalSwitch, 0, 0);
        pageLayout.Controls.Add(scroll, 0, 1);
        Controls.Add(pageLayout);
        Name = "PartyRecordPage";
        ResumeLayout(false);
    }

    private DevExpress.XtraEditors.XtraScrollableControl scroll;
    private TableLayoutPanel details;
    private TableLayoutPanel pageLayout;
    private DevExpress.XtraEditors.ToggleSwitch additionalSwitch;
}
