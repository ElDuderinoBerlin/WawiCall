using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyRecordPage
{
    private readonly CancellationTokenSource _editingLifetime = new();
    private readonly List<RecordSectionEdit> _sectionEdits = [];
    private PartyTagsEditor? _tagEditor;
    private CollapsibleSection? _tagSection;
    private readonly List<TableLayoutPanel> _sectionRows = [];
    private Func<bool> _canWrite = static () => false;
    internal bool HasUnsavedChanges => _tagEditor?.HasUnsavedChanges == true || _sectionEdits.Any(edit => edit.IsDirty);

    public void GuardWrites(Func<bool> canWrite) => _canWrite = canWrite;

    public void ShowTags(bool visible)
    {
        if (_tagSection is not { } section) return;
        section.Visible = visible;
    }

    public void AddSection(PartyRecordSection section)
    {
        if (section.Tags is { } tags)
        {
            _tagEditor = new PartyTagsEditor
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 3, 3, 3)
            };
            _tagEditor.Bind(tags, () => _canWrite(), _editingLifetime.Token);
            var rows = CreateSectionRows();
            rows.RowCount = 1;
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rows.Controls.Add(_tagEditor, 1, 0);
            _tagSection = AddRecordSection(section.Caption, rows, expanded: true);
            AlignFields();
            return;
        }
        var target = CreateSectionRows();
        AddSectionEditor(target, section);
        AddRecordSection(section.Caption, target, expanded: false);
        AlignFields();
    }

    private void AddSectionEditor(TableLayoutPanel target, PartyRecordSection section)
    {
        var editor = new RecordSectionEdit(section, () => _canWrite(), _editingLifetime.Token);
        _sectionEdits.Add(editor);
        AddFullWidthRow(target, editor.Layout);
    }

    private static void AddFullWidthRow(TableLayoutPanel target, Control child)
    {
        var row = target.RowCount++;
        target.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        target.Controls.Add(child, 0, row);
        target.SetColumnSpan(child, 2);
    }

    private static TableLayoutPanel CreateSectionRows()
    {
        var rows = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = Padding.Empty
        };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return rows;
    }

    private CollapsibleSection AddRecordSection(string caption, TableLayoutPanel content, bool expanded)
    {
        var section = new CollapsibleSection
        {
            Caption = caption,
            Expanded = expanded,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            TabIndex = details.RowCount
        };
        if (_sectionRows.Count == 0) section.Content.PaddingChanged += RecordLayout_Changed;
        section.Content.Controls.Add(content, 0, 0);
        _sectionRows.Add(content);
        var row = details.RowCount++;
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        details.Controls.Add(section, 0, row);
        return section;
    }

    private sealed class RecordSectionEdit
    {
        private readonly PartyRecordSection _section;
        private readonly CancellationToken _token;
        private readonly Func<bool> _canWrite;
        private readonly BaseEdit?[] _inputs;
        private readonly Control[] _values;
        private string[] _original;
        private readonly SimpleButton _save = new() { Text = "Speichern" };
        private readonly SimpleButton _cancel = new() { Text = "Abbrechen" };
        private readonly TableLayoutPanel _actions = new()
        {
            ColumnCount = 2, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Left, Margin = Padding.Empty
        };
        private readonly LabelControl _status = new()
        {
            AutoSizeMode = LabelAutoSizeMode.Vertical, Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 3, 3, 3)
        };
        private bool _busy;

        internal TableLayoutPanel Layout { get; } = new()
        {
            ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty,
            Anchor = AnchorStyles.Left | AnchorStyles.Right
        };

        internal int LabelWidth => Layout.Controls.OfType<LabelControl>()
            .Where(label => Layout.GetColumn(label) == 0)
            .Select(label => TextRenderer.MeasureText(label.Text, label.Font).Width + label.Margin.Horizontal)
            .DefaultIfEmpty().Max();

        internal void Align(int labelWidth, int valueWidth)
        {
            if (Layout.ColumnStyles[0].Width == labelWidth && Layout.ColumnStyles[1].Width == valueWidth) return;
            Layout.SuspendLayout();
            Layout.ColumnStyles[0].Width = labelWidth;
            Layout.ColumnStyles[1].Width = valueWidth;
            UpdateActionLayout();
            Layout.ResumeLayout();
        }

        internal bool IsDirty => _busy || !_original.SequenceEqual(Draft());

        internal RecordSectionEdit(PartyRecordSection section, Func<bool> canWrite, CancellationToken token)
        {
            _section = section;
            _canWrite = canWrite;
            _token = token;
            _original = section.Fields.Select(field => field.Value).ToArray();
            _inputs = new BaseEdit?[section.Fields.Count];
            _values = new Control[section.Fields.Count];
            Layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
            Layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
            Layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (var index = 0; index < _inputs.Length; index++)
            {
                var field = section.Fields[index];
                var caption = new LabelControl
                {
                    Text = field.Caption,
                    AutoSizeMode = LabelAutoSizeMode.Vertical,
                    Anchor = AnchorStyles.Left | AnchorStyles.Right,
                    Margin = new Padding(0, 3, 3, 3)
                };
                caption.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
                Layout.Controls.Add(caption, 0, index);
                Control value;
                if (!field.CanWrite || section.Save is null)
                {
                    var label = new LabelControl
                    {
                        Text = field.Value, AutoSizeMode = LabelAutoSizeMode.Vertical
                    };
                    label.Appearance.TextOptions.WordWrap = DevExpress.Utils.WordWrap.Wrap;
                    caption.Anchor |= AnchorStyles.Top;
                    value = label;
                }
                else
                {
                    BaseEdit input = field.Boolean ? new CheckEdit { Text = "", Checked = field.Value == "true" }
                        : field.Choices is { } choices ? CreateChoice(choices)
                        : field.Multiline ? new MemoEdit() : new TextEdit();
                    if (!field.Boolean) input.Text = field.Value;
                    input.AccessibleName = field.Caption;
                    input.EditValueChanged += Input_Changed;
                    value = _inputs[index] = input;
                }
                value.Anchor = value is LabelControl
                    ? AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                    : AnchorStyles.Left | AnchorStyles.Right;
                value.Margin = new Padding(0, 3, 3, 3);
                _values[index] = value;
                Layout.Controls.Add(value, 1, index);
            }
            if (_inputs.All(input => input is null)) return;
            _actions.Controls.Add(_save, 0, 0);
            _actions.Controls.Add(_cancel, 1, 0);
            Layout.Controls.Add(_actions, 1, _inputs.Length);
            Layout.Controls.Add(_status, 1, _inputs.Length + 1);
            _save.Click += Save_Click;
            _cancel.Click += Cancel_Click;
            _save.SizeChanged += Action_SizeChanged;
            _cancel.SizeChanged += Action_SizeChanged;
            Layout.DpiChangedAfterParent += Action_SizeChanged;
            UpdateActions();
        }

        private void Action_SizeChanged(object? sender, EventArgs e) => UpdateActionLayout();

        private void UpdateActionLayout()
        {
            if (_actions.Parent is null) return;
            var margin = new Padding(0, Layout.LogicalToDeviceUnits(8), 0, 0);
            if (_actions.Margin != margin) _actions.Margin = margin;
            var width = Layout.ColumnStyles[1].Width;
            var combinedWidth = _save.Width + _save.Margin.Horizontal + _cancel.Width + _cancel.Margin.Horizontal;
            var wrap = combinedWidth > width;
            var position = wrap ? new TableLayoutPanelCellPosition(0, 1) : new TableLayoutPanelCellPosition(1, 0);
            if (_actions.GetCellPosition(_cancel).Equals(position)) return;
            _actions.SuspendLayout();
            try
            {
                if (wrap) _actions.RowCount = 2;
                _actions.SetCellPosition(_cancel, position);
                if (!wrap) _actions.RowCount = 1;
            }
            finally { _actions.ResumeLayout(); }
        }

        private static ComboBoxEdit CreateChoice(IReadOnlyList<string> choices)
        {
            var edit = new ComboBoxEdit();
            edit.Properties.TextEditStyle = DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor;
            foreach (var choice in choices) edit.Properties.Items.Add(choice);
            return edit;
        }

        private string[] Draft() => _inputs.Select((input, index) => input is CheckEdit check
            ? check.Checked ? "true" : "false" : input?.Text ?? _original[index]).ToArray();
        private void Input_Changed(object? sender, EventArgs e) => UpdateActions();
        private void UpdateActions()
        {
            var dirty = IsDirty;
            _save.Visible = _cancel.Visible = dirty;
            _save.Enabled = _cancel.Enabled = !_busy && dirty;
        }

        private void Cancel_Click(object? sender, EventArgs e)
        {
            for (var index = 0; index < _inputs.Length; index++)
                if (_inputs[index] is CheckEdit check) check.Checked = _original[index] == "true";
                else if (_inputs[index] is { } input) input.Text = _original[index];
            _status.Text = "";
        }

        private async void Save_Click(object? sender, EventArgs e)
        {
            if (_busy || !IsDirty || _section.Save is null) return;
            if (!_canWrite())
            {
                _status.Text = "Die Lexware-Verbindung ist für dieses Gespräch nicht freigegeben.";
                return;
            }
            var values = Draft();
            _busy = true;
            Layout.Enabled = false;
            _status.Text = "Wird gespeichert …";
            try
            {
                await _section.Save(values, _token);
                _original = values;
                if (!Layout.IsDisposed)
                {
                    if (_section.SavedFields?.Invoke() is { } saved && saved.Count == _values.Length)
                    {
                        _original = saved.Select(field => field.Value).ToArray();
                        for (var index = 0; index < _values.Length; index++)
                            if (_values[index] is CheckEdit check) check.Checked = _original[index] == "true";
                            else _values[index].Text = _original[index];
                    }
                    _status.Text = "Gespeichert.";
                }
            }
            catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
            catch (PartyMasterDataConflictException error)
            {
                if (!Layout.IsDisposed) _status.Text = error.Message;
            }
            catch (PartyMasterDataValidationException error)
            {
                if (!Layout.IsDisposed) _status.Text = error.Message;
            }
            catch (Exception)
            {
                if (!Layout.IsDisposed) _status.Text = "Lexware konnte die Änderung nicht bestätigen.";
            }
            finally
            {
                _busy = false;
                if (!Layout.IsDisposed) { Layout.Enabled = true; UpdateActions(); }
            }
        }
    }
}
