using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private bool _supportsMasterDataEditing;
    private bool _editingMasterData;
    private bool _openingMasterEditor;

    private async Task<IPartyRecordView?> LoadPartyRecordAsync(ICallViewOperation operation)
    {
        var handle = await _workspace!.Views.OpenAsync("master-data", operation.Context.Party, operation.CancellationToken);
        return await PublishPartyRecordAsync(operation, handle);
    }

    private async Task<IPartyRecordView?> PublishPartyRecordAsync(ICallViewOperation operation, IPluginViewHandle handle)
    {
        var workspace = _workspace!;
        IPluginViewHandle? unpublished = handle;
        IPluginViewHandle? previous = null;
        try
        {
            var control = handle.View;
            if (control is not IPartyRecordView page || page.SelectedParty?.Key != operation.Context.Party)
                throw new InvalidOperationException("Die Stammdatenansicht passt nicht zum ausgewählten Geschäftspartner.");
            if (!await operation.PublishAsync(workspace.Dispatcher, () =>
            {
                if (_recordViewSelection != operation.Context.Party)
                {
                    _pendingTab = null;
                    SelectCallTab(masterTab);
                }
                previous = _recordView;
                previous?.View.Hide();
                _recordView = handle;
                _recordViewSelection = operation.Context.Party;
                unpublished = null;
                detailsLabel.Visible = false;
                control.Dock = DockStyle.Fill;
                detailsScroll.Controls.Add(control);
                control.BringToFront();
            })) return null;
            return page;
        }
        finally
        {
            if (previous is not null) await previous.DisposeAsync();
            if (unpublished is not null) await unpublished.DisposeAsync();
        }
    }

    private void ClearPartyRecord()
    {
        if (_recordView is not { } active) return;
        active.View.Hide();
        _recordView = null;
        _recordViewSelection = null;
        detailsLabel.Visible = true;
        TrackLoad(active.DisposeAsync().AsTask());
    }

    private void UpdateMasterEditAction()
    {
        if (editMasterButton is null) return;
        editMasterButton.Visible = _supportsMasterDataEditing && !_editingMasterData;
        editMasterButton.Enabled = !_openingMasterEditor && _stopTask is null && Context is not null
            && _workspace?.CanUseBusinessDirectory == true;
    }

    private void EditMaster_Click(object? sender, EventArgs e)
    {
        if (_workspace?.PartyMasterData is not { } access || _scope?.Current is not { } current
            || current != _businessContext || _stopTask is not null || _openingMasterEditor || _businessOwner is not { } owner) return;
        TrackLoad(OpenMasterEditorAsync(access, owner));
    }

    private async Task OpenMasterEditorAsync(IPartyMasterDataAccess access, PartyKey owner)
    {
        using var waiting = new UiWaitCursor(this);
        using var operation = _scope!.BeginOperation(_stopping.Token);
        _openingMasterEditor = true;
        UpdateMasterEditAction();
        try
        {
            var data = await access.GetAsync(owner, operation.CancellationToken);
            await operation.PublishAsync(_workspace!.Dispatcher, () =>
            {
                if (data?.Party.Key != owner)
                {
                    statusLabel.Text = "Für diesen Datensatz bietet das Wawi-Plugin keine bearbeitbare Stammdatenanschrift.";
                    return;
                }
                masterEditor.Bind(data);
                _editingMasterData = true;
                detailsScroll.Visible = false;
                masterEditor.Visible = true;
                UpdateContentExtent();
                masterEditor.FocusFirstField();
            });
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!operation.CancellationToken.IsCancellationRequested)
                statusLabel.Text = PageOperation.Describe(error);
        }
        finally
        {
            _openingMasterEditor = false;
            if (!_stopping.IsCancellationRequested) UpdateMasterEditAction();
        }
    }

    private void MasterEditor_SaveRequested(object? sender, EventArgs e)
    {
        if (_workspace?.PartyMasterData is { } access && _editingMasterData && _stopTask is null
            && masterEditor.Original?.Party.Key == _businessOwner)
            TrackLoad(SaveMasterEditorAsync(access));
    }

    private async Task SaveMasterEditorAsync(IPartyMasterDataAccess access)
    {
        if (!masterEditor.TryGetChanges(out var changes)) return;
        var original = masterEditor.Original!;
        using var waiting = new UiWaitCursor(this);
        masterEditor.SetBusy(true);
        masterEditor.ShowStatus("Stammdaten werden gespeichert …");
        try
        {
            var saved = await access.SaveAsync(original, changes, _stopping.Token);
            if (saved.Party.Key != original.Party.Key)
                throw new InvalidOperationException("Unexpected source identity.");
            masterEditor.Bind(saved);
            CloseMasterEditor();
            if (_recordView is null) ShowMasterPreview(saved.Party);
            else QueueLoad();
            if (Context is { } context)
            {
                var contact = context.Party.OwnerExternalId is not null;
                _tabOwnerName = saved.Party.DisplayName;
                selectionLabel.Text = context.CompanyName + " · " + saved.Party.DisplayName + (contact ? " · " + context.PartyName : "");
                TabTitleChanged?.Invoke(this);
            }
            statusLabel.Text = "Stammdaten gespeichert.";
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { }
        catch (Exception error) { masterEditor.ShowStatus(PageOperation.Describe(error)); }
        finally { if (!IsDisposed) masterEditor.SetBusy(false); }
    }

    private void MasterEditor_CancelRequested(object? sender, EventArgs e) => CloseMasterEditor();

    private void CloseMasterEditor()
    {
        _editingMasterData = false;
        masterEditor.Visible = false;
        detailsScroll.Visible = true;
        UpdateMasterEditAction();
        UpdateContentExtent();
    }

    private void ShowMasterPreview(Party? owner)
    {
        detailsLabel.Text = owner is null
            ? "Der zugeordnete Kunden- oder Lieferantendatensatz ist in diesem Mandanten nicht verfügbar."
            : "Nummer: " + (owner.Number ?? "–") + "\nE-Mail: " + string.Join(", ",
                owner.Emails.Select(email => email.OriginalValue).Append(owner.Email)
                    .OfType<string>().Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase).DefaultIfEmpty("–"))
                + "\n" + string.Join("\n", owner.Phones.Concat(owner.Addresses.SelectMany(address => address.Phones))
                    .Select(phone => phone.OriginalValue).Distinct(StringComparer.Ordinal))
                + "\n" + string.Join("\n", owner.Addresses.Select(address => string.Join(" ", new[] { address.Street,
                    address.HouseNumber, address.PostalCode, address.City }.Where(value => !string.IsNullOrEmpty(value)))));
    }
}
