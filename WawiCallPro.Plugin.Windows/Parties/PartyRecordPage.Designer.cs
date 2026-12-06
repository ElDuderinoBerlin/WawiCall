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
        sections = new DevExpress.XtraBars.Navigation.AccordionControl();
        SuspendLayout();
        scroll.Dock = DockStyle.Fill;
        scroll.AutoScroll = true;
        scroll.Controls.Add(details);
        details.AutoSize = true;
        details.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        details.ColumnCount = 2;
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132F));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        details.Dock = DockStyle.Top;
        details.Margin = Padding.Empty;
        sections.Name = "sections";
        sections.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        sections.Margin = Padding.Empty;
        sections.BorderStyle = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder;
        sections.ScrollBarMode = DevExpress.XtraBars.Navigation.ScrollBarMode.Hidden;
        sections.ExpandElementMode = DevExpress.XtraBars.Navigation.ExpandElementMode.Multiple;
        sections.AnimationType = DevExpress.XtraBars.Navigation.AnimationType.None;
        sections.ExpandItemOnHeaderClick = true;
        sections.ExpandStateChanged += SectionExpansion_Changed;
        sections.HandleCreated += SectionExpansion_Changed;
        pageLayout.Dock = DockStyle.Fill;
        pageLayout.ColumnCount = 1;
        pageLayout.RowCount = 1;
        pageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pageLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        pageLayout.Controls.Add(scroll, 0, 0);
        Controls.Add(pageLayout);
        Name = "PartyRecordPage";
        ResumeLayout(false);
    }

    private DevExpress.XtraEditors.XtraScrollableControl scroll;
    private TableLayoutPanel details;
    private TableLayoutPanel pageLayout;
    private DevExpress.XtraBars.Navigation.AccordionControl sections;
}
