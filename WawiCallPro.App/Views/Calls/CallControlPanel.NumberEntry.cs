using System.ComponentModel;
using DevExpress.Data;
using DevExpress.Data.Filtering;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using WawiCallPro.App.Hosting;

namespace WawiCallPro.App.Views;

public partial class CallControlPanel
{
    private readonly BindingList<RecentDialNumber> _numberChoices = [];
    private AppWorkspace? _numberWorkspace;
    private AppUiState? _numberState;

    internal void ConfigureRecentNumbers(AppWorkspace? workspace, AppUiState? state)
    {
        _numberWorkspace = workspace;
        _numberState = state;
    }

    private void LoadNumberChoices()
    {
        consultationNumber.EditValue = null;
        _numberChoices.Clear();
        if (_numberWorkspace is not { } workspace || _numberState is null) return;
        foreach (var number in _numberState.ReadRecentDialNumbers(workspace.Secrets, workspace.Configuration.UserSettings.RecentDialNumberCount))
            _numberChoices.Add(number);
    }

    private void RememberConsultationNumber(string destination)
    {
        if (_numberWorkspace is not { } workspace || _numberState is not { } state || _call is not { } call) return;
        var region = call.Company is { } company
            ? workspace.Configuration.Current.Options.FindCompanySettings(company)?.DefaultPhoneRegion ?? "DE"
            : "DE";
        state.RememberDialNumber(workspace.Secrets, workspace.Configuration.UserSettings.RecentDialNumberCount, destination, region);
    }

    private void ConsultationNumber_AutoSearch(object? sender, LookUpEditAutoSearchEventArgs e) =>
        e.SetParameters([nameof(RecentDialNumber.SearchText)], RecentDialNumber.Compact(e.Text),
            FindPanelParserKind.And, FilterCondition.Contains);

    private void ConsultationNumber_PopupFilter(object? sender, PopupFilterEventArgs e)
    {
        var criteria = e.Criteria;
        var number = RecentDialNumber.Compact(consultationNumber.Text);
        if (criteria is null && number.Length > 0)
            criteria = new FunctionOperator(FunctionOperatorType.Contains, new OperandProperty(nameof(RecentDialNumber.SearchText)), number);
        e.Criteria = GroupOperator.And(criteria, new BinaryOperator(nameof(RecentDialNumber.Key), "", BinaryOperatorType.NotEqual));
    }

    private void ConsultationNumber_ProcessNewValue(object? sender, ProcessNewValueEventArgs e)
    {
        if (e.DisplayValue is not string { Length: > 0 } number) return;
        EnsureEditableNumber(number);
        e.Handled = true;
    }

    private void EnsureEditableNumber(string number)
    {
        if (_numberChoices.Any(item => item.Number == number)) return;
        if (_numberChoices.Count > 0 && _numberChoices[^1].Key.Length == 0)
            _numberChoices[^1] = new(number, "", "");
        else
            _numberChoices.Add(new(number, "", ""));
    }
}
