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
        Controls.Add(scroll);
        Name = "PartyRecordPage";
        ResumeLayout(false);
    }

    private DevExpress.XtraEditors.XtraScrollableControl scroll;
    private TableLayoutPanel details;
}
