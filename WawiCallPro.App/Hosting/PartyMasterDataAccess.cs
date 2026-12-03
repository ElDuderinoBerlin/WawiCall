using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.App.Hosting;

public interface IPartyMasterDataAccess
{
    Task<PartyMasterData?> GetAsync(PartyKey key, CancellationToken token);
    Task<PartyMasterData> SaveAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken token);
}

/// <summary>Routes editing through the active plugin lifetime and business access checks.</summary>
internal sealed class PartyMasterDataAccess(IProductPluginRuntime plugins) : IPartyMasterDataAccess
{
    public Task<PartyMasterData?> GetAsync(PartyKey key, CancellationToken token) =>
        plugins.UseAsync((plugin, ct) => plugin.ProductLine == key.Company.ProductLine
            && plugin is IWawiCallPluginMasterData editable
            ? editable.MasterData.GetMasterDataAsync(key, ct)
            : Task.FromResult<PartyMasterData?>(null), token);

    public Task<PartyMasterData> SaveAsync(PartyMasterData original, PartyMasterFields changes, CancellationToken token) =>
        plugins.UseAsync((plugin, ct) =>
        {
            if (plugin.ProductLine != original.Party.Key.Company.ProductLine || plugin is not IWawiCallPluginMasterData editable)
                throw new NotSupportedException();
            return editable.MasterData.SaveMasterDataAsync(original, changes, ct);
        }, token);
}
