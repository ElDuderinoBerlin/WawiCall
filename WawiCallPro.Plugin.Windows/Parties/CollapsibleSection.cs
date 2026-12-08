using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Forms.Design;
using DevExpress.Utils.Svg;
using DevExpress.XtraEditors;

namespace WawiCallPro.Plugin.Windows;

[Designer(typeof(CollapsibleSection.ContentDesigner))]
public sealed partial class CollapsibleSection : XtraUserControl
{
    private const int HeaderPadding = 12;
    private const int GlyphSize = 12;
    private const int GlyphGap = 6;

    private static readonly SvgImage ClosedGlyph = CreateGlyph("M4 2l4 4-4 4");
    private static readonly SvgImage OpenGlyph = CreateGlyph("M2 4l4 4 4-4");
    private bool _expanded = true;
    private object? _pendingExpansion;
    private bool _updatingHeaderMetrics;
    private Padding _contentPadding;

    public CollapsibleSection()
    {
        InitializeComponent();
        UpdateHeader();
        UpdateHeaderMetrics(this, EventArgs.Empty);
        headerButton.HandleCreated += UpdateHeaderMetrics;
        headerButton.DpiChangedAfterParent += UpdateHeaderMetrics;
        headerButton.FontChanged += UpdateHeaderMetrics;
        headerButton.PaddingChanged += UpdateHeaderMetrics;
        contentLayout.PaddingChanged += ContentPadding_Changed;
        var appearance = headerButton.LookAndFeel;
        appearance.StyleChanged += UpdateHeaderMetrics;
        Disposed += (_, _) => appearance.StyleChanged -= UpdateHeaderMetrics;
    }

    [DefaultValue("")]
    public string Caption
    {
        get => headerButton.Text;
        set
        {
            headerButton.Text = value;
            UpdateHeader();
        }
    }

    [DefaultValue(true)]
    public bool Expanded
    {
        get => _expanded;
        set
        {
            _pendingExpansion = null;
            if (_expanded == value) return;
            _expanded = value;
            if (!value && contentLayout.ContainsFocus) headerButton.Focus();
            contentLayout.Visible = value;
            UpdateHeader();
            if (headerButton.IsHandleCreated && headerButton.AccessibilityObject is ControlAccessibleObject accessibility)
                accessibility.NotifyClients(AccessibleEvents.DescriptionChange);
            ExpandedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public TableLayoutPanel Content => contentLayout;

    public event EventHandler? ExpandedChanged;

    private async void Header_Click(object? sender, EventArgs e)
    {
        if (Expanded || _pendingExpansion is not null)
        {
            Expanded = false;
            return;
        }

        var request = new object();
        _pendingExpansion = request;
        // Let the input handler finish before expanding and laying out the section on the UI thread.
        await Task.Yield();
        if (_pendingExpansion != request) return;
        _pendingExpansion = null;
        if (!IsDisposed && !Disposing && Visible) Expanded = true;
    }

    private void UpdateHeader()
    {
        headerButton.ImageOptions.SvgImage = Expanded ? OpenGlyph : ClosedGlyph;
        headerButton.AccessibleName = Caption;
        headerButton.AccessibleDescription = Expanded ? "Aufgeklappt" : "Zugeklappt";
    }

    private void UpdateHeaderMetrics(object? sender, EventArgs e)
    {
        if (_updatingHeaderMetrics || Disposing || IsDisposed) return;
        _updatingHeaderMetrics = true;
        try
        {
            var padding = headerButton.LogicalToDeviceUnits(HeaderPadding);
            headerButton.Padding = new Padding(padding, 0, padding, 0);
            var glyphSize = headerButton.LogicalToDeviceUnits(GlyphSize);
            headerButton.ImageOptions.SvgImageSize = new Size(glyphSize, glyphSize);
            var gap = headerButton.LogicalToDeviceUnits(GlyphGap);
            headerButton.ImageOptions.ImageToTextIndent = gap;
            var inset = padding + glyphSize + gap;
            if (headerButton.IsHandleCreated)
            {
                var view = headerButton.GetButtonViewInfo();
                view.CalcViewInfo();
                inset = Math.Max(inset, view.TextBounds.Left);
            }
            _contentPadding = new Padding(inset, 0, 0, 0);
            contentLayout.Padding = _contentPadding;
        }
        finally { _updatingHeaderMetrics = false; }
    }

    private void ContentPadding_Changed(object? sender, EventArgs e)
    {
        // WinForms scales Padding independently of the caption position calculated by DevExpress.
        if (contentLayout.Padding != _contentPadding) contentLayout.Padding = _contentPadding;
    }

    private static SvgImage CreateGlyph(string path)
    {
        var svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="12" height="12" viewBox="0 0 12 12">
              <path d="{path}" fill="none" stroke="#000000" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"/>
            </svg>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(svg));
        return SvgImage.FromStream(stream);
    }

    internal sealed class ContentDesigner : ControlDesigner
    {
        public override void Initialize(IComponent component)
        {
            base.Initialize(component);
            if (component is CollapsibleSection section) EnableDesignMode(section.Content, nameof(Content));
        }
    }
}
