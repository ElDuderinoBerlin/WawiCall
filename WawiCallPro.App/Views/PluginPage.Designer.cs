#nullable disable

namespace WawiCallPro.App.Views;

partial class PluginPage
{
    private System.ComponentModel.IContainer components;


    protected override void Dispose(bool disposing)
    {
        if (disposing) { DisposePage(); if (components != null) components.Dispose(); }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        switchProgress = new DevExpress.XtraWaitForm.ProgressPanel();
        detailsTab = new DevExpress.XtraTab.XtraTabPage();
        detailsTab.Name = "detailsTab";
        detailsRoot = new System.Windows.Forms.TableLayoutPanel();
        detailsScroll = new DevExpress.XtraEditors.XtraScrollableControl();
        backButton = new DevExpress.XtraEditors.SimpleButton();
        capabilitiesLayout = new System.Windows.Forms.TableLayoutPanel();
        capabilitiesBackButton = new DevExpress.XtraEditors.SimpleButton();
        installedLayout = new System.Windows.Forms.TableLayoutPanel();
        headerLayout = new System.Windows.Forms.TableLayoutPanel();
        detailLayout = new System.Windows.Forms.TableLayoutPanel();
        detailsGroup = new DevExpress.XtraEditors.GroupControl();
        pluginDetailLabel = new DevExpress.XtraEditors.LabelControl();
        layout = new System.Windows.Forms.TableLayoutPanel();
        refreshButton = new DevExpress.XtraEditors.SimpleButton();
        capabilitiesButton = new DevExpress.XtraEditors.SimpleButton();
        pluginTabs = new DevExpress.XtraTab.XtraTabControl();
        installedTab = new DevExpress.XtraTab.XtraTabPage();
        installedTab.Name = "installedTab";
        capabilitiesTab = new DevExpress.XtraTab.XtraTabPage();
        capabilitiesTab.Name = "capabilitiesTab";
        catalogGrid = new DevExpress.XtraGrid.GridControl();
        catalogView = new DevExpress.XtraGrid.Views.Items.ItemsView();
        grid = new DevExpress.XtraGrid.GridControl();
        view = new DevExpress.XtraGrid.Views.Grid.GridView();
        System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(PluginPage));
        catalogView.HtmlTemplate.Template = resources.GetString("PluginCard.Template");
        catalogView.HtmlTemplate.Styles = resources.GetString("PluginCard.Styles");
        catalogView.EmptyViewHtmlTemplate.Template = resources.GetString("PluginCard.EmptyTemplate");
        SuspendLayout();
        layout.Dock = System.Windows.Forms.DockStyle.Fill;
        layout.ColumnCount = 1;
        layout.RowCount = 3;
        layout.Padding = new System.Windows.Forms.Padding(8);
        layout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        pluginTabs.Dock = System.Windows.Forms.DockStyle.Fill;
        pluginTabs.BorderStyle = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder;
        pluginTabs.BorderStylePage = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder;
        pluginTabs.ShowTabHeader = DevExpress.Utils.DefaultBoolean.False;
        pluginTabs.TabPages.AddRange(new DevExpress.XtraTab.XtraTabPage[] { installedTab, detailsTab, capabilitiesTab });
        installedTab.Text = "Installierte Plugins";
        capabilitiesTab.Text = "Fähigkeiten";
        installedTab.Controls.Add(installedLayout);
        installedLayout.Dock = System.Windows.Forms.DockStyle.Fill;
        installedLayout.ColumnCount = 1;
        installedLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        installedLayout.RowCount = 1;
        installedLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));

        installedLayout.Controls.Add(catalogGrid, 0, 0);
        detailsTab.Controls.Add(detailsRoot);
        detailsTab.Text = "Plugin-Details";
        detailsTab.PageVisible = false;
        detailsRoot.Dock = System.Windows.Forms.DockStyle.Fill;
        detailsRoot.ColumnCount = 1;
        detailsRoot.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        detailsRoot.RowCount = 2;
        detailsRoot.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        detailsRoot.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        detailsRoot.Controls.Add(backButton, 0, 0);
        detailsRoot.Controls.Add(detailsScroll, 0, 1);
        backButton.Text = "Zur Plugin-Übersicht";
        backButton.ToolTip = "Zur Pluginübersicht zurückkehren.";
        backButton.AutoSize = true;
        backButton.Anchor = System.Windows.Forms.AnchorStyles.Left;
        backButton.Click += CatalogBack_Click;
        detailsScroll.Dock = System.Windows.Forms.DockStyle.Fill;
        detailsScroll.AutoScroll = true;
        detailsScroll.Controls.Add(detailsGroup);
        detailsGroup.Text = "Plugin-Details";
        detailsGroup.AutoSize = true;
        detailsGroup.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
        detailsGroup.Dock = System.Windows.Forms.DockStyle.Top;
        detailsGroup.SizeChanged += DetailsGroup_SizeChanged;
        detailsGroup.Controls.Add(detailLayout);
        detailLayout.AutoSize = true;
        detailLayout.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
        detailLayout.Dock = System.Windows.Forms.DockStyle.Top;
        detailLayout.Padding = new System.Windows.Forms.Padding(8);
        detailLayout.ColumnCount = 1;
        detailLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        detailLayout.RowCount = 2;
        detailLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        detailLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        detailLayout.Controls.Add(pluginDetailLabel, 0, 0);
        detailLayout.Controls.Add(capabilitiesButton, 0, 1);
        pluginDetailLabel.AutoSizeMode = DevExpress.XtraEditors.LabelAutoSizeMode.Vertical;
        pluginDetailLabel.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        capabilitiesTab.PageVisible = false;
        capabilitiesTab.Controls.Add(capabilitiesLayout);
        capabilitiesLayout.Dock = System.Windows.Forms.DockStyle.Fill;
        capabilitiesLayout.ColumnCount = 1;
        capabilitiesLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        capabilitiesLayout.RowCount = 2;
        capabilitiesLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        capabilitiesLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        capabilitiesLayout.Controls.Add(capabilitiesBackButton, 0, 0);
        capabilitiesLayout.Controls.Add(grid, 0, 1);
        capabilitiesBackButton.Text = "Zur Plugin-Übersicht";
        capabilitiesBackButton.ToolTip = "Von den unterstützten Funktionen zur Pluginübersicht zurückkehren.";
        capabilitiesBackButton.AutoSize = true;
        capabilitiesBackButton.Anchor = System.Windows.Forms.AnchorStyles.Left;
        capabilitiesBackButton.Click += CatalogBack_Click;
        catalogGrid.Dock = System.Windows.Forms.DockStyle.Fill;
        catalogView.BorderStyle = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder;
        catalogGrid.MainView = catalogView;
        catalogGrid.ViewCollection.AddRange(new DevExpress.XtraGrid.Views.Base.BaseView[] { catalogView });
        catalogView.GridControl = catalogGrid;
        catalogView.FocusedRowChanged += Catalog_FocusedRowChanged;
        catalogView.ElementMouseClick += Catalog_ElementMouseClick;
        catalogView.QueryItemTemplate += Catalog_QueryItemTemplate;
        catalogGrid.KeyDown += Catalog_KeyDown;
        catalogView.OptionsFind.AlwaysVisible = false;
        grid.Dock = System.Windows.Forms.DockStyle.Fill;
        grid.MainView = view;
        grid.ViewCollection.AddRange(new DevExpress.XtraGrid.Views.Base.BaseView[] { view });
        view.GridControl = grid;
        view.OptionsBehavior.Editable = false;
        view.OptionsView.ShowGroupPanel = false;
        view.OptionsFind.AlwaysVisible = false;
        refreshButton.Name = "refreshButton";
        refreshButton.ToolTip = "Den Pluginstatus und die verfügbaren Plugins neu laden.";
        refreshButton.Text = "Liste aktualisieren";
        refreshButton.AutoSize = true;
        refreshButton.Click += Refresh_Click;
        capabilitiesButton.Name = "capabilitiesButton";
        capabilitiesButton.ToolTip = "Anzeigen, welche Funktionen das ausgewählte Plugin anbietet.";
        capabilitiesButton.Text = "Fähigkeiten prüfen";
        capabilitiesButton.AutoSize = true;
        capabilitiesButton.Anchor = System.Windows.Forms.AnchorStyles.Left;
        capabilitiesButton.Click += Capabilities_Click;


        headerLayout.AutoSize = true;
        headerLayout.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
        headerLayout.Dock = System.Windows.Forms.DockStyle.Top;
        headerLayout.ColumnCount = 2;
        headerLayout.RowCount = 1;
        headerLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        headerLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        headerLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        headerLayout.Controls.Add(refreshButton, 1, 0);
        layout.Controls.Add(headerLayout, 0, 0);
        layout.Controls.Add(pluginTabs, 0, 1);

        switchProgress.Name = "switchProgress";
        switchProgress.AutoHeight = true;
        switchProgress.ShowCaption = false;
        switchProgress.ShowDescription = false;
        switchProgress.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
        switchProgress.Visible = false;
        switchProgress.Margin = new System.Windows.Forms.Padding(6);
        layout.Controls.Add(switchProgress, 0, 2);
        Controls.Add(layout);
        Size = new System.Drawing.Size(860, 540);
        AutoScaleDimensions = new System.Drawing.SizeF(7F, 14F);
        AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
        Name = "PluginPage";
        ResumeLayout(false);
    }
    private DevExpress.XtraWaitForm.ProgressPanel switchProgress;
    private DevExpress.XtraTab.XtraTabPage detailsTab;
    private System.Windows.Forms.TableLayoutPanel detailsRoot;
    private DevExpress.XtraEditors.XtraScrollableControl detailsScroll;
    private DevExpress.XtraEditors.SimpleButton backButton;
    private System.Windows.Forms.TableLayoutPanel capabilitiesLayout;
    private DevExpress.XtraEditors.SimpleButton capabilitiesBackButton;
    private System.Windows.Forms.TableLayoutPanel installedLayout;
    private System.Windows.Forms.TableLayoutPanel headerLayout;
    private System.Windows.Forms.TableLayoutPanel detailLayout;
    private DevExpress.XtraEditors.GroupControl detailsGroup;
    private DevExpress.XtraEditors.LabelControl pluginDetailLabel;
    private System.Windows.Forms.TableLayoutPanel layout;
    private DevExpress.XtraEditors.SimpleButton refreshButton;
    private DevExpress.XtraEditors.SimpleButton capabilitiesButton;
    private DevExpress.XtraTab.XtraTabControl pluginTabs;
    private DevExpress.XtraTab.XtraTabPage installedTab;
    private DevExpress.XtraTab.XtraTabPage capabilitiesTab;
    private DevExpress.XtraGrid.GridControl catalogGrid;
    private DevExpress.XtraGrid.Views.Items.ItemsView catalogView;
    private DevExpress.XtraGrid.GridControl grid;
    private DevExpress.XtraGrid.Views.Grid.GridView view;
}
