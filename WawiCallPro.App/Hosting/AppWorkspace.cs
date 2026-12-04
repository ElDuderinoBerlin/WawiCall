using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WawiCallPro.Core.Companies;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Plugins;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Office;
using WawiCallPro.Plugin.Windows;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Operations;
using WawiCallPro.Utilities.Persistence;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.App.Hosting;

/// <summary>Common application services; ERP models and source access stay inside the active plugin.</summary>
public sealed class AppWorkspace(
    ApplicationDescriptor application,
    ApplicationConfigurationService configuration,
    ConfigurationStore settings,
    ISecretProtector secrets,
    ICommunicationDatabase database,
    IBusinessDirectory directory,
    IProductPluginRuntime plugins,
    CompanyContext companies,
    ICallHistoryService history,
    ApplicationPaths paths,
    IPluginViewAccess views,
    IUiDispatcher dispatcher,
    IPhoneCacheService phoneCache,
    ITelephonyService? telephony,
    ITelephonyConnection? telephonyConnection,
    IDatabaseSetupService databaseSetup,
    ICompanyPhoneMatchingService phoneMatching,
    IPhoneSearchIndexService phoneSearch,
    ICallerMatchDecisionService callerDecisions,
    IPhoneNumberInterpreter phoneInterpreter,
    ICallViewScopeFactory callScopes,
    ICallAssociationService callAssociations,
    IPhoneNumberDiagnostics numberDiagnostics,
    CallNotesSessionFactory callNotes,
    IAppAutoStart autoStart,
    MailApplication mail,
    ILogger<AppWorkspace>? settingsLogger,
    WawiCallPro.Audio.IHistoryRecordingPlayback? recordingPlayback = null,
    HistoryRecordingFiles? recordingFiles = null,
    WawiCallPro.Utilities.Plugins.IFunctionPluginRuntime? functionPlugins = null,
    IPartySearch? partySearch = null,
    WawiCallPro.Audio.IAudioFileConversion? audioFiles = null,
    WawiCallPro.Utilities.Licensing.IProductLicenseService? licenses = null,
    IRecordingDirectoryInventory? recordingInventory = null,
    WawiCallPro.Audio.IAnnouncementAudio? announcementAudio = null,
    WawiCallPro.Audio.IAnnouncementSpeech? announcementSpeech = null,
    ILogWindowService? logWindow = null,
    ICompanyRepository? callCompanies = null,
    WawiCallPro.Audio.IAudioSelfTest? audioSelfTest = null,
    IPartyMasterDataAccess? partyMasterData = null)
{
    internal ILogWindowService? LogWindow => logWindow;
    internal WawiCallPro.Audio.IAudioSelfTest? AudioSelfTest => audioSelfTest;
    internal IPartyMasterDataAccess? PartyMasterData => partyMasterData;
    internal ICompanyRepository? CallCompanies => callCompanies;

    public void ReportSettings(OperationEvent notice)
    {
        if (SettingsMessages.Get(notice) is null) throw new ArgumentOutOfRangeException(nameof(notice));
        if (settingsLogger is not null) OperationEvents.Write(settingsLogger, notice);
    }
    internal WawiCallPro.Audio.IHistoryRecordingPlayback? RecordingPlayback => recordingPlayback;
    internal HistoryRecordingFiles? RecordingFiles => recordingFiles;
    internal IRecordingDirectoryInventory? RecordingInventory => recordingInventory;
    public ITelephonyService? Telephony { get; } = telephony;
    public ITelephonyConnection? TelephonyConnection { get; } = telephonyConnection;
    public ApplicationDescriptor Application { get; } = application;
    public ApplicationConfigurationService Configuration { get; } = configuration;
    public ConfigurationStore Settings { get; } = settings;
    public ISecretProtector Secrets { get; } = secrets;
    public ICommunicationDatabase Database { get; } = database;
    public IDatabaseSetupService DatabaseSetup { get; } = databaseSetup;
    public IBusinessDirectory Directory { get; } = directory;
    public IPartySearch? PartySearch { get; } = partySearch;
    internal WawiCallPro.Audio.IAudioFileConversion? AudioFiles { get; } = audioFiles;
    internal WawiCallPro.Audio.IAnnouncementAudio? AnnouncementAudio { get; } = announcementAudio;
    internal WawiCallPro.Audio.IAnnouncementSpeech? AnnouncementSpeech { get; } = announcementSpeech;
    internal AnnouncementCloudQuota? AnnouncementQuota { get; set; }
    internal AppBusinessCacheTrace? BusinessCacheTrace { get; set; }
    internal WawiCallPro.Utilities.Licensing.IProductLicenseService? Licenses => licenses;
    public IProductPluginRuntime Plugins { get; } = plugins;
    public WawiCallPro.Utilities.Plugins.IFunctionPluginRuntime? FunctionPlugins { get; } = functionPlugins;
    public bool CanUseBusinessDirectory => Plugins.IsLoaded && (Plugins is not IProductPluginAvailability availability || availability.CanUseActivePlugin);
    public CompanyContext Companies { get; } = companies;
    public ICallHistoryService History { get; } = history;
    public ApplicationPaths Paths { get; } = paths;
    public IPluginViewAccess Views { get; } = views;
    public IUiDispatcher Dispatcher { get; } = dispatcher;
    public IPhoneCacheService PhoneCache { get; } = phoneCache;
    public ICompanyPhoneMatchingService PhoneMatching { get; } = phoneMatching;
    public IPhoneSearchIndexService PhoneSearch { get; } = phoneSearch;
    public ICallerMatchDecisionService CallerDecisions { get; } = callerDecisions;
    public IPhoneNumberInterpreter PhoneInterpreter { get; } = phoneInterpreter;
    public ICallViewScopeFactory CallScopes { get; } = callScopes;
    public ICallAssociationService CallAssociations { get; } = callAssociations;
    public IPhoneNumberDiagnostics NumberDiagnostics { get; } = numberDiagnostics;
    public CallNotesSessionFactory CallNotes { get; } = callNotes;
    public IAppAutoStart AutoStart { get; } = autoStart;
    public MailApplication Mail { get; } = mail;

    public Task<PluginSummary> GetPluginAsync(CancellationToken cancellationToken) =>
        Plugins.UseAsync(async (plugin, token) =>
        {
            var descriptors = ImmutableArray<PluginViewDescriptor>.Empty;
            if (plugin is IWawiCallPluginViews windows)
                await Dispatcher.InvokeAsync(() => descriptors = windows.GetViews().ToImmutableArray(), token);
            return new PluginSummary(plugin.Name, plugin.Version.ToString(), plugin.ProductLine.ToString(), descriptors)
            {
                SupportsMasterDataEditing = plugin is IWawiCallPluginMasterData
            };
        }, cancellationToken);
}

public sealed record PluginSummary(string Name, string Version, string ProductLine, ImmutableArray<PluginViewDescriptor> Views)
{
    public bool SupportsMasterDataEditing { get; init; }
}
