#nullable disable
using DevExpress.Utils;
using DevExpress.XtraEditors;

namespace WawiCallPro.Plugin.Windows;

partial class CollapsibleSection
{
    private void InitializeComponent()
    {
        sectionLayout = new TableLayoutPanel();
        contentLayout = new TableLayoutPanel();
        headerButton = new SimpleButton();
        SuspendLayout();
        sectionLayout.SuspendLayout();
        headerButton.Name = "headerButton";
        headerButton.AutoSize = true;
        headerButton.Dock = DockStyle.Fill;
        headerButton.Margin = Padding.Empty;
        headerButton.Appearance.FontStyleDelta = FontStyle.Bold;
        headerButton.Appearance.Options.UseTextOptions = true;
        headerButton.Appearance.TextOptions.HAlignment = HorzAlignment.Near;
        headerButton.ImageOptions.ImageToTextAlignment = ImageAlignToText.LeftCenter;
        headerButton.ImageOptions.AllowGlyphSkinning = DefaultBoolean.True;
        headerButton.Click += Header_Click;
        contentLayout.Name = "contentLayout";
        contentLayout.AutoSize = true;
        contentLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        contentLayout.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        contentLayout.Margin = Padding.Empty;
        contentLayout.ColumnCount = 1;
        contentLayout.RowCount = 1;
        contentLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        contentLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentLayout.TabIndex = 1;
        sectionLayout.AutoSize = true;
        sectionLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        sectionLayout.Dock = DockStyle.Top;
        sectionLayout.Margin = Padding.Empty;
        sectionLayout.ColumnCount = 1;
        sectionLayout.RowCount = 2;
        sectionLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        sectionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sectionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sectionLayout.Controls.Add(headerButton, 0, 0);
        sectionLayout.Controls.Add(contentLayout, 0, 1);
        Controls.Add(sectionLayout);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;
        Name = "CollapsibleSection";
        sectionLayout.ResumeLayout(false);
        ResumeLayout(false);
    }

    private TableLayoutPanel sectionLayout;
    private TableLayoutPanel contentLayout;
    private SimpleButton headerButton;
}
