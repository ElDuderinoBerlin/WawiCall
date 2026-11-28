#nullable disable
namespace WawiCallPro.App.Views;

partial class FrmStartupSplashScreen
{
    private System.ComponentModel.IContainer components;

    protected override void Dispose(bool disposing)
    {
        if (disposing && components != null) components.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(FrmStartupSplashScreen));
        rootLayout = new System.Windows.Forms.TableLayoutPanel();
        contentLayout = new System.Windows.Forms.TableLayoutPanel();
        splashArtwork = new DevExpress.XtraEditors.SvgImageBox();
        lblTitle = new DevExpress.XtraEditors.LabelControl();
        lblSubtitle = new DevExpress.XtraEditors.LabelControl();
        lblStatus = new DevExpress.XtraEditors.LabelControl();
        lblVersion = new DevExpress.XtraEditors.LabelControl();
        lblPlugins = new DevExpress.XtraEditors.LabelControl();
        progressBar = new Quantarix.DevExpressExtensions.Controls.PulsingProgressBarControl();
        ((System.ComponentModel.ISupportInitialize)splashArtwork).BeginInit();
        rootLayout.SuspendLayout();
        contentLayout.SuspendLayout();
        SuspendLayout();
        rootLayout.Name = "rootLayout";
        rootLayout.Dock = System.Windows.Forms.DockStyle.Fill;
        rootLayout.Padding = new System.Windows.Forms.Padding(16);
        rootLayout.ColumnCount = 2;
        rootLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 28F));
        rootLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 72F));
        rootLayout.RowCount = 1;
        rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        rootLayout.Controls.Add(splashArtwork, 0, 0);
        rootLayout.Controls.Add(contentLayout, 1, 0);
        splashArtwork.Name = "splashArtwork";
        splashArtwork.Dock = System.Windows.Forms.DockStyle.Fill;
        splashArtwork.BackColor = System.Drawing.Color.Transparent;
        splashArtwork.SvgImage = (DevExpress.Utils.Svg.SvgImage)resources.GetObject("splashArtwork.SvgImage");
        splashArtwork.SvgImageColorizationMode = DevExpress.Utils.SvgImageColorizationMode.None;
        splashArtwork.SizeMode = DevExpress.XtraEditors.SvgImageSizeMode.Zoom;
        splashArtwork.Margin = new System.Windows.Forms.Padding(8, 8, 24, 8);
        splashArtwork.TabStop = false;
        contentLayout.Name = "contentLayout";
        contentLayout.Dock = System.Windows.Forms.DockStyle.Fill;
        contentLayout.ColumnCount = 1;
        contentLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        contentLayout.RowCount = 7;
        contentLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        contentLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        contentLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        contentLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        contentLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        contentLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        contentLayout.Controls.Add(lblTitle, 0, 0);
        contentLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        contentLayout.Controls.Add(lblSubtitle, 0, 1);
        contentLayout.Controls.Add(progressBar, 0, 3);
        contentLayout.Controls.Add(lblStatus, 0, 4);
        contentLayout.Controls.Add(lblPlugins, 0, 5);
        contentLayout.Controls.Add(lblVersion, 0, 6);
        lblTitle.Name = "lblTitle";
        lblTitle.Text = "WawiCallPro";
        lblTitle.Appearance.FontSizeDelta = 8;
        lblTitle.Appearance.FontStyleDelta = System.Drawing.FontStyle.Bold;
        lblTitle.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        lblTitle.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        lblTitle.Margin = new System.Windows.Forms.Padding(0, 8, 0, 8);
        lblSubtitle.Name = "lblSubtitle";
        lblSubtitle.Text = "Telefonie und Warenwirtschaft";
        lblSubtitle.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        lblSubtitle.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        lblSubtitle.Margin = new System.Windows.Forms.Padding(0, 0, 0, 12);
        lblStatus.Name = "lblStatus";
        lblStatus.Text = "Start wird vorbereitet …";
        lblStatus.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        lblStatus.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        lblStatus.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        lblStatus.Margin = new System.Windows.Forms.Padding(0, 0, 0, 12);
        lblVersion.Name = "lblVersion";
        lblPlugins.Name = "lblPlugins";
        lblPlugins.Text = "Geladene Plugins: noch keine";
        lblPlugins.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
        lblPlugins.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        lblPlugins.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        lblPlugins.Margin = new System.Windows.Forms.Padding(0, 0, 0, 12);
        lblVersion.Text = "v…";
        lblVersion.Anchor = System.Windows.Forms.AnchorStyles.Right;
        lblVersion.Margin = new System.Windows.Forms.Padding(0, 0, 0, 0);
        progressBar.Name = "progressBar";
        progressBar.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        progressBar.AnimationDuration = 480;
        progressBar.Position = 0;
        progressBar.Size = new System.Drawing.Size(300, 88);
        progressBar.MinimumSize = new System.Drawing.Size(0, 88);
        progressBar.TrackThickness = 8;
        progressBar.TrackLeftInset = 36;
        progressBar.TrackRightInset = 36;
        progressBar.UseParentBackground = true;
        progressBar.UseRoundedCorners = true;
        progressBar.UseSkinColors = false;
        progressBar.Margin = new System.Windows.Forms.Padding(0);
        AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
        AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
        ClientSize = new System.Drawing.Size(480, 297);
        Controls.Add(rootLayout);
        FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
        ControlBox = false;
        ShowInTaskbar = false;
        StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
        Text = "WawiCallPro";
        Name = "FrmStartupSplashScreen";
        ((System.ComponentModel.ISupportInitialize)splashArtwork).EndInit();
        contentLayout.ResumeLayout(false);
        contentLayout.PerformLayout();
        rootLayout.ResumeLayout(false);
        ResumeLayout(false);
    }
    private System.Windows.Forms.TableLayoutPanel rootLayout;
    private System.Windows.Forms.TableLayoutPanel contentLayout;
    private DevExpress.XtraEditors.SvgImageBox splashArtwork;
    private DevExpress.XtraEditors.LabelControl lblTitle;
    private DevExpress.XtraEditors.LabelControl lblSubtitle;
    private DevExpress.XtraEditors.LabelControl lblStatus;
    private DevExpress.XtraEditors.LabelControl lblVersion;
    private DevExpress.XtraEditors.LabelControl lblPlugins;
    private Quantarix.DevExpressExtensions.Controls.PulsingProgressBarControl progressBar;
}
