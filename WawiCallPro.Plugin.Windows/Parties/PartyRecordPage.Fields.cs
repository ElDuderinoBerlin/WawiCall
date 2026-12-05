using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.Plugin.Windows;

public sealed partial class PartyRecordPage
{
    private readonly CancellationTokenSource _editingLifetime = new();
    private readonly List<RecordSectionEdit> _sectionEdits = [];
    private Func<bool> _canWrite = static () => false;
    internal bool HasUnsavedChanges => _sectionEdits.Any(edit => edit.IsDirty);

    public void GuardWrites(Func<bool> canWrite) => _canWrite = canWrite;

    public void AddSection(PartyRecordSection section)
    {
        var editor = new RecordSectionEdit(section, () => _canWrite(), _editingLifetime.Token);
        _sectionEdits.Add(editor);
        var heading = new LabelControl { Text = section.Caption, Anchor = AnchorStyles.Top | AnchorStyles.Left };
        heading.Appearance.FontStyleDelta = FontStyle.Bold;
        var row = details.RowCount++;
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        details.Controls.Add(heading, 0, row);
        details.Controls.Add(editor.Layout, 1, row);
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
        private readonly LabelControl _status = new()
        {
            AutoSizeMode = LabelAutoSizeMode.Vertical, Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        private bool _busy;

        internal TableLayoutPanel Layout { get; } = new()
        {
            ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Left | AnchorStyles.Right
        };

        internal bool IsDirty => _busy || !_original.SequenceEqual(Draft());

        internal RecordSectionEdit(PartyRecordSection section, Func<bool> canWrite, CancellationToken token)
        {
            _section = section;
            _canWrite = canWrite;
            _token = token;
            _original = section.Fields.Select(field => field.Value).ToArray();
            _inputs = new BaseEdit?[section.Fields.Count];
            _values = new Control[section.Fields.Count];
            Layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (var index = 0; index < _inputs.Length; index++)
            {
                var field = section.Fields[index];
                Layout.Controls.Add(new LabelControl { Text = field.Caption, Anchor = AnchorStyles.Left }, 0, index);
                Control value;
                if (!field.CanWrite || section.Save is null)
                    value = new LabelControl { Text = field.Value, AutoSizeMode = LabelAutoSizeMode.Vertical };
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
                value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                _values[index] = value;
                Layout.Controls.Add(value, 1, index);
            }
            if (_inputs.All(input => input is null)) return;
            var actions = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Anchor = AnchorStyles.Left };
            actions.Controls.Add(_save, 0, 0);
            actions.Controls.Add(_cancel, 1, 0);
            Layout.Controls.Add(actions, 1, _inputs.Length);
            Layout.Controls.Add(_status, 1, _inputs.Length + 1);
            _save.Click += Save_Click;
            _cancel.Click += Cancel_Click;
            UpdateActions();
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
        private void UpdateActions() => _save.Enabled = _cancel.Enabled = !_busy && IsDirty;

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
