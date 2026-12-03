using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.Interfaces.Plugins;

/// <summary>A Wawi plugin that supplies editable master data for its own records.</summary>
public interface IWawiCallPluginMasterData : IWawiCallPlugin
{
    IPartyMasterDataDirectory MasterData { get; }
}
