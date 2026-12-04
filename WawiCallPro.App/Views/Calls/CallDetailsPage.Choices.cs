using System.Collections.Immutable;
using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private CallerMatchDecision? _choiceDecision;
    private PhoneLineContext? _choiceLine;
    private bool _applyingChoice;
    private bool _bindingChoices;

    internal void DisplayLookupChoices(CallerMatchDecision decision)
    {
        if (IsDisposed || ReferenceEquals(_choiceDecision, decision)) return;
        _choiceDecision = decision;
        var rows = decision.Groups.SelectMany(group => group.Candidates.Select(candidate =>
        {
            var role = candidate.Party.Kind switch
            {
                PartyKind.Customer => "Kunde",
                PartyKind.Supplier => "Lieferant",
                PartyKind.CustomerContact => "Kundenkontakt",
                _ => "Lieferantenkontakt"
            };
            var name = candidate.OwnerDisplayName is { Length: > 0 } owner
                ? $"{candidate.DisplayName} ({owner})" : candidate.DisplayName;
            return new ChoiceRow(candidate.Party, name, group.Company.DisplayName, role, candidate.Number ?? candidate.OwnerNumber);
        })).ToArray();
        var selected = decision.Selection?.Party ?? choiceEdit.EditValue as PartyKey;
        _bindingChoices = true;
        try
        {
            choiceEdit.Properties.DataSource = rows;
            choiceEdit.EditValue = rows.Any(row => row.Party == selected) ? selected : null;
        }
        finally { _bindingChoices = false; }
        UpdateChoiceControls();
    }

    private void UpdateChoiceControls()
    {
        var rowCount = (choiceEdit.Properties.DataSource as ChoiceRow[])?.Length ?? 0;
        var available = _workspace?.CanUseBusinessDirectory == true &&
            (rowCount > 1 || rowCount == 1 && Context is null && _choiceDecision?.Selection is null);
        choiceEdit.Visible = available;
        choiceEdit.Enabled = !_applyingChoice;
    }

    private void ChoiceEdit_EditValueChanged(object? sender, EventArgs e)
    {
        if (_bindingChoices || _applyingChoice || _workspace?.CanUseBusinessDirectory != true || _choiceDecision is null ||
            _stopTask is not null || choiceEdit.EditValue is not PartyKey party || party == Context?.Party) return;
        TrackLoad(ApplyChoiceAsync(party));
    }

    private async Task ApplyChoiceAsync(PartyKey party)
    {
        var workspace = _workspace!;
        var token = _stopping.Token;
        _applyingChoice = true;
        UpdateChoiceControls();
        try
        {
            var decision = _choiceDecision!;
            var current = workspace.PhoneSearch.GetStatus();
            if (current.Generation != decision.IndexGeneration ||
                current.State is not (PhoneSearchScopeState.Ready or PhoneSearchScopeState.Partial))
            {
                await workspace.PhoneSearch.RefreshAsync(token);
                var address = Call.RemoteAddress;
                if (string.IsNullOrWhiteSpace(address.OriginalValue)) address = address with { OriginalValue = address.E164 };
                var incoming = workspace.PhoneInterpreter.InterpretIncoming(address, _choiceLine);
                var result = await Task.Run(() => workspace.PhoneSearch.Find(incoming, token), token);
                decision = AppCallAssociation.RespectDialCompany(
                    workspace.CallerDecisions.Evaluate(result, new(workspace.Companies.Current.Company?.Key)), Call);
                current = workspace.PhoneSearch.GetStatus();
                DisplayLookupChoices(decision);
            }
            if (current.Generation != decision.IndexGeneration ||
                !decision.Groups.SelectMany(group => group.Candidates).Any(candidate => candidate.Party == party))
            {
                statusLabel.Text = "Die Trefferliste wurde aktualisiert. Bitte erneut auswählen.";
                return;
            }
            decision = decision with
            {
                Lookup = decision.Lookup with { IsComplete = current.IsComplete },
                Groups = decision.Groups.Select(group => group with
                {
                    Company = current.Companies.Single(company => company.Company == group.Company.Company)
                }).ToImmutableArray()
            };
            await AcceptAsync(workspace.CallerDecisions.Choose(decision, party), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) { if (!IsDisposed) statusLabel.Text = PageOperation.Describe(exception); }
        finally
        {
            if (!IsDisposed && !_stopping.IsCancellationRequested)
                choiceEdit.EditValue = Context?.Party;
            _applyingChoice = false;
            if (!IsDisposed) UpdateChoiceControls();
        }
    }

    private sealed record ChoiceRow(PartyKey Party, string Name, string Company, string Role, string? Number)
    {
        public string Text => $"{Name} · {Company}";
    }
}
