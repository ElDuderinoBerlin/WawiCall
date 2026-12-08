using DevExpress.XtraBars.Navigation;
using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Views;

public partial class CallDetailsPage
{
    private bool _editingMasterData;

    internal void RefreshTagVisibility()
    {
        if (_workspace is not { } workspace || _recordView?.View is not PartyRecordPage record) return;
        record.ShowTags(workspace.Configuration.UserSettings.ShowCustomerTags);
        UpdateContentExtent();
    }

    private async Task<IPartyRecordView?> LoadPartyRecordAsync(ICallViewOperation operation, bool supportsEditing)
    {
        if (_recordView is { HasUnsavedChanges: true, View: IPartyRecordView draft }) return draft;
        var workspace = _workspace!;
        var party = operation.Context.Party;
        Action? publishEditor = null;
        if (supportsEditing && workspace.PartyMasterData is { } access && workspace.CanUseBusinessDirectory)
        {
            var owner = party.OwnerExternalId is not { } ownerId ? party : new PartyKey(party.Company,
                party.Kind == PartyKind.CustomerContact ? PartyKind.Customer : PartyKind.Supplier, ownerId);
            try
            {
                var data = await access.GetAsync(owner, operation.CancellationToken);
                publishEditor = () => BindMasterEditor(owner, data);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                publishEditor = () => statusLabel.Text = PageOperation.Describe(error);
            }
        }
        var handle = await workspace.Views.OpenAsync("master-data", party, operation.CancellationToken);
        return await PublishPartyRecordAsync(operation, handle, publishEditor);
    }

    private async Task<IPartyRecordView?> PublishPartyRecordAsync(ICallViewOperation operation,
        IPluginViewHandle handle, Action? publishEditor)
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
                if (_recordView is { HasUnsavedChanges: true, View: IPartyRecordView draft })
                {
                    page = draft;
                    return;
                }
                previous = _recordView;
                if (control is PartyRecordPage record)
                {
                    record.ShowTags(workspace.Configuration.UserSettings.ShowCustomerTags);
                    record.UseHostScrolling();
                    record.FieldAlignmentChanged += (_, _) => AlignMasterEditor();
                    record.GuardWrites(() => !_stopping.IsCancellationRequested && workspace.CanUseBusinessDirectory
                        && Context?.Party == page.SelectedParty?.Key);
                }
                UiButtonSizing.Attach(control, useNativeHeight: true);
                control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                control.Margin = Padding.Empty;
                var scrollOffset = detailsScroll.AutoScrollPosition;
                detailsScroll.SuspendLayout();
                masterContent.SuspendLayout();
                recordHost.SuspendLayout();
                try
                {
                    _recordView = handle;
                    _recordViewSelection = operation.Context.Party;
                    unpublished = null;
                    recordHost.Controls.Add(control, 0, 0);
                    if (previous is not null) recordHost.Controls.Remove(previous.View);
                    detailsLabel.Visible = false;
                    publishEditor?.Invoke();
                }
                finally
                {
                    recordHost.ResumeLayout();
                    masterContent.ResumeLayout();
                    detailsScroll.ResumeLayout();
                }
                AlignMasterEditor();
                if (previous is not null)
                    detailsScroll.AutoScrollPosition = new Point(-scrollOffset.X, -scrollOffset.Y);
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
        recordHost.Controls.Remove(active.View);
        detailsScroll.AutoScrollPosition = Point.Empty;
        _recordView = null;
        _recordViewSelection = null;
        masterEditor.AlignWithRecord(0);
        masterEditor.AlignLabelInset(0);
        detailsLabel.Visible = true;
        TrackLoad(active.DisposeAsync().AsTask());
    }

    private async Task OpenMasterEditorAsync(ICallViewOperation operation, IPartyMasterDataAccess access, PartyKey owner)
    {
        try
        {
            var data = await access.GetAsync(owner, operation.CancellationToken);
            await operation.PublishAsync(_workspace!.Dispatcher, () => BindMasterEditor(owner, data));
        }
        catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            await operation.PublishAsync(_workspace!.Dispatcher, () => statusLabel.Text = PageOperation.Describe(error));
        }
    }

    private void BindMasterEditor(PartyKey owner, PartyMasterData? data)
    {
        if (masterEditor.HasUnsavedChanges) return;
        if (data?.Party.Key != owner)
        {
            CloseMasterEditor();
            return;
        }
        if (!_editingMasterData) masterEditorItem.Expanded = true;
        masterEditor.Bind(data);
        _editingMasterData = true;
        masterEditorSection.Visible = true;
        MasterEditorSection_LayoutChanged(this, EventArgs.Empty);
    }

    private bool _sizingMasterEditor;

    private void MasterEditorSection_LayoutChanged(object? sender, EventArgs e)
    {
        if (_sizingMasterEditor || masterEditorSection is null || !masterEditorSection.Visible || IsDisposed) return;
        if (masterEditorSection.GetViewInfo() is not AccordionControlViewInfo { ElementsInfo.Count: > 0 } view) return;
        _sizingMasterEditor = true;
        try
        {
            var height = view.ElementsInfo[0].HeaderBounds.Bottom;
            if (masterEditorItem.Expanded)
            {
                var contentHeight = masterEditor.GetPreferredSize(new Size(masterEditorContainer.ClientSize.Width, 0)).Height;
                if (masterEditorContainer.Height != contentHeight) masterEditorContainer.Height = contentHeight;
                height += contentHeight;
            }
            height += LogicalToDeviceUnits(2);
            if (masterEditorSection.Height != height) masterEditorSection.Height = height;
            AlignMasterEditor();
        }
        finally { _sizingMasterEditor = false; }
    }

    private void AlignMasterEditor()
    {
        if (_recordView?.View is not PartyRecordPage record || !record.IsHandleCreated || !masterEditor.IsHandleCreated) return;
        masterEditor.AlignWithRecordFields(record.FieldLabelOrigin, record.FieldValueOrigin);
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

    private void MasterEditor_CancelRequested(object? sender, EventArgs e)
    {
        if (masterEditor.Original is { } original) masterEditor.Bind(original);
    }

    private void CloseMasterEditor()
    {
        _editingMasterData = false;
        masterEditorSection.Visible = false;
        masterEditor.Clear();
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
