using System.Collections.Immutable;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Plugin.Windows;

public interface IPluginViewHandle : IPluginLifetimeResource
{
    Control View { get; }
    bool HasUnsavedChanges => false;
}
public interface IPluginViewAccess
{
    Task<IPluginViewHandle> OpenAsync(string viewId, PartyKey party, CancellationToken cancellationToken = default);
    Task<IPluginViewHandle> RefreshAsync(string viewId, PartyKey party, CancellationToken cancellationToken = default) =>
        OpenAsync(viewId, party, cancellationToken);
    Task<IPluginViewHandle?> OpenCachedPartyRecordAsync(PartyKey selected, ImmutableArray<Party> data, CancellationToken token) =>
        Task.FromResult<IPluginViewHandle?>(null);
    Task<IPluginSettingsHandle?> OpenSettingsAsync(WawiCallPro.Interfaces.Plugins.IPluginConnectionEditContext context,
        CancellationToken cancellationToken = default) => Task.FromResult<IPluginSettingsHandle?>(null);
}
/// <summary>Creation and lease disposal run on the host UI dispatcher. Runtime owns outstanding handles until stop.</summary>
public sealed class PluginViewAccess(IProductPluginRuntime runtime, IUiDispatcher dispatcher) : IPluginViewAccess
{
    private readonly IPartyChartPreferences? _chartPreferences;

    public PluginViewAccess(IProductPluginRuntime runtime, IUiDispatcher dispatcher, IPartyChartPreferences chartPreferences)
        : this(runtime, dispatcher) => _chartPreferences = chartPreferences;

    public async Task<IPluginViewHandle?> OpenCachedPartyRecordAsync(PartyKey selected, ImmutableArray<Party> data, CancellationToken token)
    {
        Handle? created = null;
        try
        {
            return await runtime.UseAsync<IPluginViewHandle?>(async (plugin, ct) =>
            {
                if (plugin is not ICachedPartyRecordViews records || plugin.ProductLine != selected.Company.ProductLine) return null;
                await dispatcher.InvokeAsync(() => created = new Handle(records.CreateCachedPartyRecord(selected, data), dispatcher), ct);
                return created;
            }, token);
        }
        catch
        {
            if (created is not null) await created.DisposeAsync();
            throw;
        }
    }

    public async Task<IPluginSettingsHandle?> OpenSettingsAsync(IPluginConnectionEditContext context, CancellationToken cancellationToken = default)
    {
        SettingsHandle? created = null;
        try
        {
            return await runtime.UseAsync<IPluginSettingsHandle?>(async (plugin, token) =>
            {
                if (plugin is not IWawiCallPluginSettings { HasConnectionSettings: true } settings) return null;
                var title = settings.ConnectionSettingsTitle;
                if (string.IsNullOrWhiteSpace(title) || title.Length > 120 || title.Any(char.IsControl))
                    throw new InvalidOperationException("Invalid plugin settings title.");
                await dispatcher.InvokeAsync(() => created = new SettingsHandle(settings.CreateConnectionSettings(context), title, dispatcher), token).ConfigureAwait(false);
                return created;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch { if (created is not null) await created.DisposeAsync().ConfigureAwait(false); throw; }
    }

    private sealed class SettingsHandle(IPluginSettingsView view, string title, IUiDispatcher dispatcher) : IPluginSettingsHandle
    {
        private IPluginSettingsView? _view = view;
        private readonly SemaphoreSlim _gate = new(1);
        public string Title { get; } = title;
        public bool SupportsCompanyValidation => _view?.SupportsCompanyValidation == true;
        public async Task<WawiCallPro.Interfaces.Companies.Company?> ResolveCompanyAsync(WawiCallPro.Interfaces.Companies.CompanyKey company, CancellationToken token = default)
        {
            Task<WawiCallPro.Interfaces.Companies.Company?>? result = null;
            await dispatcher.InvokeAsync(() => result = (_view ?? throw new ObjectDisposedException(nameof(SettingsHandle))).ResolveCompanyAsync(company, token), token).ConfigureAwait(false);
            return await result!.ConfigureAwait(false);
        }
        public Control View => _view?.View ?? throw new ObjectDisposedException(nameof(SettingsHandle));
        public bool HasUnsavedChanges => _view?.HasUnsavedChanges == true;
        public void Reload(IPluginConnectionEditContext context) => (_view ?? throw new ObjectDisposedException(nameof(SettingsHandle))).Reload(context);
        public void ApplyChanges(IPluginConnectionEditContext context) => (_view ?? throw new ObjectDisposedException(nameof(SettingsHandle))).ApplyChanges(context);
        public Task LoadAsync(CancellationToken cancellationToken = default) => InvokeViewAsync(view => view.LoadAsync(cancellationToken), cancellationToken);
        public Task ValidateAsync(CancellationToken cancellationToken = default) => InvokeViewAsync(view => view.ValidateAsync(cancellationToken), cancellationToken);
        public Task StopAsync(CancellationToken cancellationToken = default) => InvokeViewAsync(view => view.StopAsync(cancellationToken), cancellationToken);
        private async Task InvokeViewAsync(Func<IPluginSettingsView, Task> operation, CancellationToken token)
        {
            Task? pending = null;
            await dispatcher.InvokeAsync(() => pending = operation(_view ?? throw new ObjectDisposedException(nameof(SettingsHandle))), token).ConfigureAwait(false);
            await pending!.ConfigureAwait(false);
        }
        public async ValueTask DisposeAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_view is not { } current) return;
                Task? stopping = null;
                await dispatcher.InvokeAsync(() => stopping = current.StopAsync()).ConfigureAwait(false);
                await stopping!.ConfigureAwait(false);
                await dispatcher.InvokeAsync(current.Dispose).ConfigureAwait(false);
                _view = null;
            }
            finally { _gate.Release(); }
        }
    }

    public Task<IPluginViewHandle> RefreshAsync(string viewId, PartyKey party, CancellationToken cancellationToken = default) =>
        OpenAsync(viewId, party, refresh: true, cancellationToken);

    public Task<IPluginViewHandle> OpenAsync(string viewId, PartyKey party, CancellationToken cancellationToken = default) =>
        OpenAsync(viewId, party, refresh: false, cancellationToken);

    private async Task<IPluginViewHandle> OpenAsync(string viewId, PartyKey party, bool refresh, CancellationToken cancellationToken)
    {
        IPluginViewHandle? created = null;
        try { return await runtime.UseAsync<IPluginViewHandle>(async (plugin, token) =>
        {
            if (plugin is not IWawiCallPluginViews views) throw new NotSupportedException("Dieses Plugin stellt keine Windows-Views bereit.");
            if (refresh && plugin is IPartyBusinessCacheInvalidation cache)
                await cache.InvalidateBusinessCacheAsync(party, token).ConfigureAwait(false);
            IPluginViewLease? lease = null;
            if (plugin is IAsyncWawiCallPluginViews asynchronous)
            {
                Task<IPluginViewLease>? loading = null;
                await dispatcher.InvokeAsync(() => loading = asynchronous.CreateViewAsync(viewId, party, token), token).ConfigureAwait(false);
                lease = await (loading ?? throw new InvalidOperationException("Plugin did not start a view request.")).ConfigureAwait(false);
            }
            else await dispatcher.InvokeAsync(() => lease = views.CreateView(viewId, party), token).ConfigureAwait(false);
            created = new Handle(lease ?? throw new InvalidOperationException("Plugin did not create a view."), dispatcher);
            await dispatcher.InvokeAsync(() =>
            {
                if (created.View is PartyOrderPage orders) orders.GuardOrderReads(runtime, plugin);
                if (created.View is PartyTopArticlesPage articles) articles.GuardPeriodReads(runtime, plugin);
                if (_chartPreferences is not null && created.View is IPartyChartView chart)
                    chart.ApplyChartPreferences(_chartPreferences.ChartPreferences);
            }, token).ConfigureAwait(false);
            return created;
        }, cancellationToken).ConfigureAwait(false); }
        catch { if (created is not null) await created.DisposeAsync().ConfigureAwait(false); throw; }
    }

    private sealed class Handle(IPluginViewLease lease, IUiDispatcher dispatcher) : IPluginViewHandle
    {
        private IPluginViewLease? _lease = lease;
        private readonly SemaphoreSlim _gate = new(1);
        public Control View => _lease?.View ?? throw new ObjectDisposedException(nameof(Handle));
        public bool HasUnsavedChanges => _lease is IPluginViewEditState edits && edits.HasUnsavedChanges;
        public async ValueTask DisposeAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_lease is not { } current) return;
                await dispatcher.InvokeAsync(current.Dispose).ConfigureAwait(false);
                _lease = null;
            }
            finally { _gate.Release(); }
        }
    }
}
