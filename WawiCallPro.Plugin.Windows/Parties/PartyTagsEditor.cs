using System.Globalization;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using DevExpress.Utils.Svg;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.Plugin.Windows;

internal sealed partial class PartyTagsEditor : XtraUserControl
{
    private PartyRecordTags? _source;
    private Func<bool> _canWrite = static () => false;
    private CancellationToken _lifetime;
    private HashSet<int> _saved = [];
    private readonly Dictionary<int, Color> _colors = [];
    private bool _busy;

    public PartyTagsEditor()
    {
        InitializeComponent();
    }

    internal bool HasUnsavedChanges => _busy || !string.IsNullOrWhiteSpace(nameEdit.Text)
        || SelectedColorId != 0 || !_saved.SetEquals(ReadSelection());

    private int SelectedColorId => colorEdit.EditValue is int id ? id : 0;

    internal void Bind(PartyRecordTags source, Func<bool> canWrite, CancellationToken lifetime)
    {
        _source = source;
        _canWrite = canWrite;
        _lifetime = lifetime;
        _saved = source.Assigned.ToHashSet();
        BindColors(source.Colors);
        foreach (var tag in source.Catalog) AddToken(tag);
        RestoreSelection();
    }

    private HashSet<int> ReadSelection() =>
        tagsEdit.SelectedItems.Cast<TokenEditToken>().Select(token => (int)token.Value).ToHashSet();

    private void RestoreSelection()
    {
        tagsEdit.EditValue = _saved.Cast<object>().ToList();
        nameEdit.Text = "";
        colorEdit.EditValue = 0;
        UpdateActions();
    }

    private void AddToken(PartyRecordTag tag)
    {
        if (TryReadRgb(tag.Color, out var rgb))
            _colors[tag.Id] = Color.FromArgb(unchecked((int)0xFF000000) | rgb);
        tagsEdit.Properties.Tokens.Add(new TokenEditToken(tag.Name, tag.Id));
    }

    private void BindColors(IReadOnlyList<PartyRecordTagColor> palette)
    {
        colorEdit.Properties.Items.Clear();
        colorImages.Clear(true);
        colorEdit.Properties.Items.Add(new ImageComboBoxItem("Ohne Farbe", 0));
        foreach (var color in palette)
        {
            if (!TryReadRgb(color.Color, out var rgb)) continue;
            var hex = "#" + rgb.ToString("X6", CultureInfo.InvariantCulture);
            var svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"{hex}\" /></svg>";
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(svg));
            var imageIndex = colorImages.Count;
            colorImages.Add(SvgImage.FromStream(stream));
            colorEdit.Properties.Items.Add(new ImageComboBoxItem(hex, color.Id, imageIndex));
        }
        colorEdit.Enabled = colorImages.Count > 0;
    }

    private static bool TryReadRgb(string? value, out int rgb)
    {
        var color = value?.Trim().TrimStart('#');
        rgb = 0;
        return color?.Length == 6 && int.TryParse(color, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
    }

    private void Tags_CustomDrawTokenBackground(object? sender, TokenEditCustomDrawTokenBackgroundEventArgs e)
    {
        if (e.Value is not int id || e.Bounds.Width < 4 || e.Bounds.Height < 4) return;
        var color = _colors.GetValueOrDefault(id, e.Info.PaintAppearance.GetForeColor());
        var bounds = Rectangle.Inflate(e.Bounds, -1, -1);
        var radius = Math.Min(LogicalToDeviceUnits(6), Math.Min(bounds.Width, bounds.Height) / 2);
        e.DefaultDraw();
        using var shape = new GraphicsPath();
        shape.AddRoundedRectangle(bounds, new Size(radius, radius));
        using var fill = new SolidBrush(Color.FromArgb(32, color));
        e.Cache.FillPath(fill, shape);
        e.Cache.DrawPath(e.Cache.GetPen(Color.FromArgb(115, color)), shape);
        e.Handled = true;
    }

    private void Editor_Changed(object? sender, EventArgs e) => UpdateActions();

    private void UpdateActions()
    {
        var dirty = !_saved.SetEquals(ReadSelection());
        var hasName = !string.IsNullOrWhiteSpace(nameEdit.Text);
        var hasDraft = dirty || hasName || SelectedColorId != 0;
        saveButton.Visible = dirty;
        cancelButton.Visible = hasDraft;
        saveButton.Enabled = !_busy && dirty;
        cancelButton.Enabled = !_busy && hasDraft;
        createButton.Enabled = !_busy && hasName;
    }

    private void Cancel_Click(object? sender, EventArgs e)
    {
        RestoreSelection();
        statusLabel.Text = "";
    }

    private async void Create_Click(object? sender, EventArgs e)
    {
        if (_source is not { } source || nameEdit.Text.Trim() is not { Length: > 0 } name) return;
        await RunWriteAsync(async () =>
        {
            var tag = await source.Create(name, SelectedColorId, _lifetime);
            if (IsDisposed || _lifetime.IsCancellationRequested) return;
            if (!tagsEdit.Properties.Tokens.Cast<TokenEditToken>().Any(token => Equals(token.Value, tag.Id))) AddToken(tag);
            tagsEdit.SelectItem(tag.Id);
            nameEdit.Text = "";
            colorEdit.EditValue = 0;
            statusLabel.Text = _saved.Contains(tag.Id) ? "Dieser Tag ist bereits zugeordnet."
                : "Tag ausgewählt. Bitte die Zuordnung speichern.";
        });
    }

    private async void Save_Click(object? sender, EventArgs e)
    {
        if (_source is not { } source) return;
        var selected = ReadSelection();
        if (_saved.SetEquals(selected)) return;
        await RunWriteAsync(async () =>
        {
            await source.Save(selected, _lifetime);
            _saved = selected;
            if (!IsDisposed) statusLabel.Text = "Zuordnung gespeichert.";
        });
    }

    private async Task RunWriteAsync(Func<Task> write)
    {
        if (_busy || _lifetime.IsCancellationRequested) return;
        if (!_canWrite())
        {
            statusLabel.Text = "Die Lexware-Verbindung ist für dieses Gespräch nicht freigegeben.";
            return;
        }

        _busy = true;
        layout.Enabled = false;
        statusLabel.Text = "Wird gespeichert …";
        try { await write(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (PartyMasterDataConflictException error) { if (!IsDisposed) statusLabel.Text = error.Message; }
        catch (PartyMasterDataValidationException error) { if (!IsDisposed) statusLabel.Text = error.Message; }
        catch (Exception) { if (!IsDisposed) statusLabel.Text = "Lexware konnte die Änderung nicht bestätigen."; }
        finally
        {
            _busy = false;
            if (!IsDisposed)
            {
                layout.Enabled = true;
                UpdateActions();
            }
        }
    }
}
