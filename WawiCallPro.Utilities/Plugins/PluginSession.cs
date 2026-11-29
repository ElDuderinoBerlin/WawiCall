using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using Quantarix.Plugin.Abstractions;
using Quantarix.Plugin.Hosting;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Utilities.Hosting;

namespace WawiCallPro.Utilities.Plugins;

public sealed class WawiCallHostServices(ICompanyContext companies, IUiDispatcher dispatcher, ICallHistoryService history) : IWawiCallHostServices
{
    public ICompanyContext Companies => companies;
    public IUiDispatcher UiDispatcher => dispatcher;
    public ICallHistoryService History => history;
}
public interface IPluginSession : IDisposable, IAsyncDisposable
{
    void Load(string absoluteDirectory);
    Task LoadAsync(string absoluteDirectory);
    IReadOnlyList<IWawiCallPlugin> GetPlugins();
}
public interface ISelectedPluginSession
{
    Task LoadSelectedAsync(string directory);
}

public interface IPluginSessionFactory
{
    IPluginSession Create(IReadOnlySet<string> tokens);
    IPluginSession CreateTrusted();
}
public sealed class PluginRuntimeException : Exception
{
    public PluginRuntimeException() : base("Das Warenwirtschaftsplugin konnte nicht geladen oder konfiguriert werden.") { }
}
public sealed class PluginSessionFactory(IServiceScopeFactory scopes, IPluginManagerFactory managers,
    IWawiCallHostServices services, ApplicationDescriptor application, IPluginTrust trust) : IPluginSessionFactory
{
    public IPluginSession CreateTrusted() => CreateSession(trust.GetAllowedTokens(), trust);
    public IPluginSession Create(IReadOnlySet<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return CreateSession(tokens, tokens.Count == 0 ? null : trust);
    }

    private IPluginSession CreateSession(IReadOnlySet<string> tokens, IPluginTrust? verifier)
    {
        var scope = scopes.CreateScope();
        try
        {
            var activated = new List<IPlugin>();
            var containers = new List<PluginServiceScope>();
            var manager = managers.CreateWithActivation(tokens, type =>
            {
                var provider = scope.ServiceProvider;
                if (type.GetCustomAttribute<PluginServicesAttribute>() is { } registration)
                {
                    var module = (IPluginServiceModule)ActivatorUtilities.CreateInstance(provider, registration.ModuleType);
                    var collection = new ServiceCollection();
                    collection.AddSingleton(services);
                    collection.AddSingleton(provider.GetRequiredService<TimeProvider>());
                    if (provider.GetService<IPluginConnectionConfiguration>() is { } configuration)
                        collection.AddSingleton(configuration);
                    module.ConfigureServices(collection);
                    var container = new PluginServiceScope(collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));
                    containers.Add(container);
                    provider = container.Services;
                }
                var plugin = (IPlugin)ActivatorUtilities.CreateInstance(provider, type);
                activated.Add(plugin); return plugin;
            });
            return new Session(scope, manager, services, application.ProductLine == "Pro" ? LexwareProductLine.Pro : LexwareProductLine.FinOffice, activated, containers)
            {
                Verifier = verifier
            };
        }
        catch { scope.Dispose(); throw; }
    }
    private sealed class PluginServiceScope(ServiceProvider container) : IDisposable, IAsyncDisposable
    {
        private readonly AsyncServiceScope _scope = container.CreateAsyncScope();
        public IServiceProvider Services => _scope.ServiceProvider;
        public void Dispose()
        {
            try { _scope.Dispose(); }
            finally { container.Dispose(); }
        }
        public async ValueTask DisposeAsync()
        {
            try { await _scope.DisposeAsync().ConfigureAwait(false); }
            finally { await container.DisposeAsync().ConfigureAwait(false); }
        }
    }

    private sealed class Session(IServiceScope scope, PluginManager manager, IWawiCallHostServices services, LexwareProductLine product, List<IPlugin> activated, List<PluginServiceScope> containers) : IPluginSession, ISelectedPluginSession
    {
        private bool _loaded;
        private bool _disposed;
        private readonly List<IDisposable> _verifiedPackages = [];
        internal IPluginTrust? Verifier { get; init; }
        public void Load(string absoluteDirectory)
        {
            try { LoadCore(absoluteDirectory); }
            catch { Dispose(); throw new PluginRuntimeException(); }
        }
        public async Task LoadAsync(string absoluteDirectory)
        {
            try { LoadCore(absoluteDirectory); }
            catch { await DisposeAsync().ConfigureAwait(false); throw new PluginRuntimeException(); }
        }
        public async Task LoadSelectedAsync(string directory)
        {
            try { LoadCore(directory, true); }
            catch { await DisposeAsync().ConfigureAwait(false); throw new PluginRuntimeException(); }
        }
        private void LoadCore(string absoluteDirectory, bool selected = false)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loaded) throw new InvalidOperationException("Plugin session is already loaded.");
            if (!Path.IsPathFullyQualified(absoluteDirectory) || !Directory.Exists(absoluteDirectory)) throw new PluginRuntimeException();
            try
            {
                if (Verifier is { } verifier)
                {
                    var directory = selected ? absoluteDirectory : Directory.EnumerateDirectories(absoluteDirectory)
                        .Single(candidate => File.Exists(Path.Combine(candidate, Path.GetFileName(candidate) + ".dll")));
                    _verifiedPackages.Add(verifier.OpenPackage(directory, "plugins"));
                    manager.LoadSelectedDirectory(directory);
                }
                else if (selected) manager.LoadSelectedDirectory(absoluteDirectory);
                else manager.LoadFromDirectory(absoluteDirectory);
                if (manager.LoadFailureCount != 0 || manager.Plugins.Count != 1 || manager.Plugins[0] is not IWawiCallPlugin plugin || plugin.ProductLine != product) throw new PluginRuntimeException();
                plugin.Configure(services);
                _loaded = true;
            }
            catch { throw new PluginRuntimeException(); }
        }
        public IReadOnlyList<IWawiCallPlugin> GetPlugins()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return manager.Plugins.Cast<IWawiCallPlugin>().ToArray();
        }
        public void Dispose()
        {
            if (_disposed) return;
            try { manager.UnloadAllAsync(ReleaseServices).AsTask().GetAwaiter().GetResult(); }
            finally { ReleasePackages(); }
            _disposed = true;
            if (manager.ShutdownFailureCount != 0) throw new PluginRuntimeException();
        }
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            foreach (var plugin in activated.OfType<IWawiCallPluginLifetime>()) await plugin.StopAsync(CancellationToken.None).ConfigureAwait(false);
            try { await manager.UnloadAllAsync(ReleaseServicesAsync).ConfigureAwait(false); }
            finally { ReleasePackages(); }
            _disposed = true;
            if (manager.ShutdownFailureCount != 0) throw new PluginRuntimeException();
        }

        private void ReleasePackages()
        {
            foreach (var package in _verifiedPackages) package.Dispose();
            _verifiedPackages.Clear();
        }

        private ValueTask ReleaseServices()
        {
            var failed = false;
            foreach (var plugin in activated.OfType<IDisposable>())
                try { plugin.Dispose(); } catch { failed = true; }
            activated.Clear();
            foreach (var container in containers.AsEnumerable().Reverse())
                try { container.Dispose(); } catch { failed = true; }
            containers.Clear();
            try { scope.Dispose(); } catch { failed = true; }
            if (failed) throw new PluginRuntimeException();
            return ValueTask.CompletedTask;
        }

        private async ValueTask ReleaseServicesAsync()
        {
            var failed = false;
            foreach (var plugin in activated)
            {
                try
                {
                    if (plugin is IAsyncDisposable asynchronousPlugin) await asynchronousPlugin.DisposeAsync().ConfigureAwait(false);
                    else if (plugin is IDisposable disposablePlugin) disposablePlugin.Dispose();
                }
                catch { failed = true; }
            }
            activated.Clear();
            foreach (var container in containers.AsEnumerable().Reverse())
                try { await container.DisposeAsync().ConfigureAwait(false); } catch { failed = true; }
            containers.Clear();
            try
            {
                if (scope is IAsyncDisposable asynchronous) await asynchronous.DisposeAsync().ConfigureAwait(false);
                else scope.Dispose();
            }
            catch { failed = true; }
            if (failed) throw new PluginRuntimeException();
        }
    }
}
