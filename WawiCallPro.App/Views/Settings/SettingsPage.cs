using DevExpress.XtraEditors;
using WawiCallPro.Plugin.Windows;
using Quantarix.DevExpressExtensions.Controls;
using WawiCallPro.App.Hosting;
using WawiCallPro.Utilities.Configuration;
using System.Collections.Immutable;
using System.ComponentModel;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.App.Views;

public partial class SettingsPage : XtraUserControl
{
    private const string CacheGridLayoutKey = "CacheSources-v1";

    private SipAdvancedSettings _sipAdvanced = new();
    private AppWorkspace? _workspace;
    private ConfigurationSnapshot? _snapshot;
    private PageOperation? _operation;
    private List<CacheCompanyRow> _cacheCompanies = [];
    private AppUiState? _state;
    private CancellationTokenSource? _cacheCancellation;
    private Func<Task>? _beforePluginSwitch;
    private Func<Task>? _afterPluginSwitch;
    private bool _arrangingButtons;
    private bool _initialBindingPending;
    private bool _settingsLoaded;
    private bool _stoppingTabs;
    private int _cacheActionColumns;
    private int _cacheActionCellWidth;
    private AutoStartState? _autoStartState;
    private byte[]? _loadedSipDraft;
    internal WawiCallPro.Utilities.Operations.OperationEvent? LastSettingsNotice { get; private set; }
    internal string LastSettingsNoticeText => LastSettingsNotice is { } notice ? WawiCallPro.Utilities.Operations.SettingsMessages.Get(notice) ?? "" : "";
    private void ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent notice)
    { LastSettingsNotice = notice; _workspace?.ReportSettings(notice); }
    internal event EventHandler? RestartRequested;
    internal event EventHandler? SaveCompleted;
    internal event EventHandler? CloseRequested;
    internal event EventHandler? ContentSizeChanged;
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<bool>? ConfirmAutomaticRecording { get; set; }

    private void AutomaticRecording_EditValueChanging(object sender, DevExpress.XtraEditors.Controls.ChangingEventArgs e)
    {
        if (_workspace is null || _snapshot?.Options.Devices.RecordConnectedCallsAutomatically != false || e.NewValue is not true)
            return;

        e.Cancel = !(ConfirmAutomaticRecording?.Invoke() ?? (XtraMessageBox.Show((Control?)FindForm() ?? this,
            "WawiCallPro zeichnet neue verbundene Gespräche nach dem Speichern automatisch auf. Das unbefugte Aufnehmen nichtöffentlich gesprochener Worte kann nach § 201 StGB strafbar sein.\n\n"
            + "Aktivieren Sie die Option nur, wenn die Aufnahme zulässig ist und alle erforderlichen Zustimmungen vor Aufnahmebeginn vorliegen. Möchten Sie die automatische Aufnahme aktivieren?",
            "Automatische Gesprächsaufnahme", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes));
    }
    internal int GetMinimumWindowHeight()
    {
        var chrome = layout.Padding.Vertical + tabs.Margin.Vertical + generalTab.Top + generalTab.Left
            + footer.MaximumSize.Height + footer.Margin.Vertical;
        if (tabs.SelectedTabPage == audioTab &&
            audioPages.SelectedTabPage is { } audioPage && (audioPage == audioDevicesTab || audioPage == audioLevelsTab))
        {
            // These pages already scroll independently. Keep the tab headers, footer and a usable viewport.
            return chrome + audioPage.Top + audioPage.Left + Font.Height * 6;
        }

        if (tabs.SelectedTabPage == generalTab) return chrome + Font.Height * 6;
        if (tabs.SelectedTabPage == appearanceTab && appearancePages.SelectedTabPage is { } displayPage)
            return chrome + displayPage.Top + displayPage.Left + Font.Height * 6;
        if (tabs.SelectedTabPage == sipTab)
        {
            var available = new Size(Math.Max(1, sipTab.ClientSize.Width), 0);
            return chrome + sipProfilesLayout.GetPreferredSize(available).Height
                + sipLayout.GetPreferredSize(available).Height + sipStandard.Top + sipStandard.Left;
        }
        if (tabs.SelectedTabPage == audioTab) return GetRequiredGeneralHeight();
        return Math.Min(GetRequiredGeneralHeight(), chrome + Font.Height * 4);
    }
    internal int GetRequiredGeneralHeight()
    {
        var width = Math.Max(1, tabs.ClientSize.Width);
        var content = Math.Max(audioLayout.GetPreferredSize(new(width, 0)).Height,
            audioLevelsLayout.GetPreferredSize(new(width, 0)).Height) + audioDevicesTab.Top + audioDevicesTab.Left;
        if (tabs.SelectedTabPage == audioTab && audioPages.SelectedTabPage == speechCloudTab)
        {
            var providerPage = speechProviderPages.SelectedTabPage;
            if (providerPage?.Controls[0] is TableLayoutPanel providerLayout)
                content = Math.Max(content, providerLayout.GetPreferredSize(new(width, 0)).Height
                    + standardSpeechLayout.GetPreferredSize(new(width, 0)).Height
                    + speechCloudTab.Top + speechCloudTab.Left + providerPage.Top + providerPage.Left);
        }
        if (tabs.SelectedTabPage == mailTab) content = Math.Max(content, mailSettingsPage.GetRequiredHeight());
        if (tabs.SelectedTabPage == wawiTab) content = Math.Max(content, wawiLayout.GetPreferredSize(new(width, 0)).Height);

        // Hidden pages may retain an old Height. Derive chrome from content and stable header/border offsets instead.
        return content + layout.Padding.Vertical + tabs.Margin.Vertical + generalTab.Top + generalTab.Left
            + footer.MaximumSize.Height + footer.Margin.Vertical;
    }
    public SettingsPage()
    {
        InitializeComponent();
        AppToolTips.Register(recordingSourceToolTips);
        InitializeRecordingStorageEditor();
        SetSipPasswordVisibility(false);
        databaseLayout.Layout += DatabaseLayout_Changed;
        SizeChanged += ButtonLayout_Changed;
        footer.Layout += General_Layout;
        generalLayout.Layout += General_Layout;
        generalLayout.PaddingChanged += GeneralContent_Changed;
        comIncomingCallsEdit.LocationChanged += GeneralContent_Changed;
        comIncomingCallsEdit.SizeChanged += GeneralContent_Changed;
        tabs.SelectedPageChanged += SettingsTab_Changed;
        appearancePages.SelectedPageChanged += SettingsTab_Changed;
        audioPages.SelectedPageChanged += SettingsTab_Changed;
        speechProviderPages.SelectedPageChanged += SettingsTab_Changed;
        standardSpeechLayout.Layout += General_Layout;
        audioLayout.Layout += General_Layout;
        audioLevelsLayout.Layout += General_Layout;
        sipProfilesLayout.Layout += General_Layout;
        sipLayout.Layout += General_Layout;
        UiButtonSizing.Attach(this);
        UiButtonSizing.ReserveCaption(microphoneMonitorButton, MicrophoneMonitorCaption);
        transportEdit.Properties.Items.AddRange(new object[] { "UDP", "TCP", "TLS" });
        sipCodecOrderEdit.Items.AddRange(new object[] { SipAdvancedSettings.DefaultCodecOrder, SipAdvancedSettings.DefaultCodecOrderWithoutG722 });
        sipCodecOrderEdit.Items.AddRange(SipCodecOrders.Choices.ToArray());
        FontChanged += ButtonLayout_Changed;
        DpiChangedAfterParent += ButtonLayout_Changed;
        cacheLayout.SizeChanged += ButtonLayout_Changed;
        matchingLayout.SizeChanged += ButtonLayout_Changed;
        var appearance = LookAndFeel;
        appearance.StyleChanged += ButtonLayout_Changed;
        Disposed += (_, _) => appearance.StyleChanged -= ButtonLayout_Changed;
        ArrangeButtons();
    }
    private void General_Layout(object? sender, LayoutEventArgs e) => ContentSizeChanged?.Invoke(this, EventArgs.Empty);
    private void GeneralContent_Changed(object? sender, EventArgs e)
    {
        var height = comIncomingCallsEdit.Bottom + comIncomingCallsEdit.Margin.Bottom + generalLayout.Padding.Bottom;
        var extent = new Size(0, height);
        if (generalScroll.AutoScrollMinSize != extent) generalScroll.AutoScrollMinSize = extent;
    }

    private void Notifications_CheckedChanged(object? sender, EventArgs e) =>
        callerWindowAttentionEdit.Enabled = notificationsEdit.Checked;
    private void SettingsTab_Changed(object? sender, DevExpress.XtraTab.TabPageChangedEventArgs e)
    {
        ArrangeButtons();
        ContentSizeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ButtonLayout_Changed(object? sender, EventArgs e) => ArrangeButtons();
    private void ArrangeButtons()
    {
        if (_arrangingButtons || IsDisposed) return;
        _arrangingButtons = true;
        try
        {
            footer.SuspendLayout(); cacheActions.SuspendLayout(); matchingButtons.SuspendLayout();
            var actionMargin = new Padding(LogicalToDeviceUnits(6));
            foreach (var button in new[] { saveButton, cancelButton, importButton, exportButton }) button.Margin = actionMargin;
            footer.Padding = actionMargin;
            ArrangeTransferActions();
            UiButtonSizing.Apply(logDirectoryBrowseButton);
            UiButtonSizing.Apply(recordingFolderBrowse, recordingFolderReset);
            UiButtonSizing.Apply(databaseSetupButton);
            UiButtonSizing.Apply(previewRingtoneButton, browseRingtoneButton);
            UiButtonSizing.Apply(speechGoogleBrowse);
            UiButtonSizing.Apply(refreshSpeechVoicesButton, speechTestButton);
            var volumeSliderHeight = captureDeviceEdit.PreferredSize.Height;
            foreach (var slider in new[] { micVolumeSlider, playVolumeSlider, ringVolumeSlider })
                slider.Height = volumeSliderHeight;
            var cacheButtons = new[] { loadCompaniesButton, refreshCacheButton, cancelCacheButton };
            foreach (var button in new[] { loadMatchingCompaniesButton, loadMatchingRuleButton, saveMatchingRuleButton })
            {
                button.Margin = new Padding(button.LogicalToDeviceUnits(4));
            }
            UiButtonSizing.Apply(loadMatchingCompaniesButton, loadMatchingRuleButton, saveMatchingRuleButton);
            UiButtonSizing.Apply(sipConnectButton, sipDisconnectButton);
            UiButtonSizing.Apply(addSipProfileButton, removeSipProfileButton);
            var cacheSize = UiButtonSizing.Apply(cacheButtons);
            var cellWidth = cacheSize.Width + loadCompaniesButton.Margin.Horizontal;
            var columns = Math.Clamp((cacheLayout.ClientSize.Width - cacheLayout.Padding.Horizontal) / Math.Max(1, cellWidth), 1, 3);
            if (columns != _cacheActionColumns || cellWidth != _cacheActionCellWidth)
            {
                _cacheActionColumns = columns;
                _cacheActionCellWidth = cellWidth;
                cacheActions.ColumnCount = columns; cacheActions.RowCount = (cacheButtons.Length + columns - 1) / columns;
                cacheActions.ColumnStyles.Clear(); cacheActions.RowStyles.Clear();
                for (var i = 0; i < columns; i++) cacheActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, cellWidth));
                for (var i = 0; i < cacheActions.RowCount; i++) cacheActions.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                for (var i = 0; i < cacheButtons.Length; i++) cacheActions.SetCellPosition(cacheButtons[i], new(i % columns, i / columns));
            }
            footer.ResumeLayout(true); cacheActions.ResumeLayout(true); matchingButtons.ResumeLayout(true);
        }
        finally { _arrangingButtons = false; }
    }

    internal void Bind(AppWorkspace workspace, bool deferInitialBinding = false)
    {
        _workspace = workspace;
        databaseSetupButton.Enabled = true;
        if (workspace.Telephony is not null) workspace.Telephony.RegistrationChanged += SipRegistration_Changed;
        UpdateSipStatus();
        _operation = new PageOperation(this, ReportSettingsNotice);
        _ringtoneOperation = new PageOperation(this, audioStatus, useWaitCursor: false);
        mailSettingsPage.Bind(workspace, SaveMailSettingsAsync, ReloadMailSettingsAsync);
        pluginPage.Bind(workspace, _state, ReportSettingsNotice);
        pluginPage.ConfigureSelection(ActivatePluginAsync);
        if (workspace.FunctionPlugins is { } functions) functionPluginsPage.Bind(functions, ReportSettingsNotice);
        else functionPluginsTab.PageVisible = false;
        numberDiagnosticsPage.Bind(workspace.NumberDiagnostics, _state);
        if (deferInitialBinding)
        {
            _initialBindingPending = true;
            tabs.Enabled = saveButton.Enabled = importButton.Enabled = exportButton.Enabled = false;
            return;
        }
        Apply(workspace.Configuration.Current);
        LoadAutoStart();
        pluginPage.RefreshCatalog();
        UpdateCachePages(workspace);
    }

    private void UpdateCachePages(AppWorkspace workspace)
    {
        var canUseDirectory = workspace.CanUseBusinessDirectory;
        businessCacheTab.PageVisible = workspace.Application.ProductLine == "Pro";
        cacheTab.PageEnabled = canUseDirectory || businessCacheTab.PageVisible;
        cacheSourcesTab.PageEnabled = diagnosticsTab.PageEnabled = canUseDirectory;
        if (!canUseDirectory && businessCacheTab.PageVisible)
            cachePages.SelectedTabPage = businessCacheTab;
    }
    internal async Task StopAsync()
    {
        _stoppingTabs = true;
        databaseSetupButton.Enabled = false;
        importButton.Enabled = exportButton.Enabled = false;
        if (_databaseDialog is { } databaseDialog)
        {
            await StopStepAsync(databaseDialog.StopAsync);
            await StopStepAsync(() => { databaseDialog.Close(); return Task.CompletedTask; });
        }
        _audioStopped = true;
        StopAudioDeviceChanges();
        await StopStepAsync(() => _audioDeviceRefresh);
        await StopStepAsync(() => _microphoneMonitorTask);
        SetDeviceEditorsEnabled(false);
        if (_ringtoneOperation is not null) await StopStepAsync(_ringtoneOperation.StopAsync);
        if (_operation is not null) await StopStepAsync(_operation.StopAsync);
        passwordEdit.Text = "";
        SetSipPasswordVisibility(false);
        await StopStepAsync(ClosePluginConnectionEditorAsync);
        await StopStepAsync(pluginPage.StopAsync);
        await StopStepAsync(functionPluginsPage.StopAsync);
        await StopStepAsync(numberDiagnosticsPage.StopAsync);
        await StopStepAsync(mailSettingsPage.StopAsync);
    }
    private async Task StopStepAsync(Func<Task> stop)
    {
        try { await stop(); }
        catch (Exception) { ReportCloseFailure(); }
    }
    internal void ReportCloseFailure() => ReportSettingsNotice(OperationEvent.SettingsCloseFailed);
    internal void ConfigurePluginSwitch(Func<Task>? beforeSwitch, Func<Task>? afterSwitch = null)
    {
        _beforePluginSwitch = beforeSwitch;
        _afterPluginSwitch = afterSwitch;
    }
    internal void SelectPluginsTab()
    {
        tabs.SelectedTabPage = pluginTab;
        pluginPages.SelectedTabPage = productPluginsTab;
    }
    internal void SelectAutomationTab(string id)
    {
        if (id == "plugin")
        {
            SelectPluginsTab();
            return;
        }
        if (id == "settings-wawi")
        {
            if (tabs.TabPages.Contains(wawiTab)) tabs.SelectedTabPage = wawiTab;
            else _selectPluginConnectionOnLoad = true;
            return;
        }
        tabs.SelectedTabPage = id switch
        {
            "settings-wawi" => wawiTab, "settings-hotkeys" => hotkeysTab,
            "settings-sip" or "settings-sip-advanced" => sipTab,
            "settings-database" => databaseTab, "settings-audio" or "settings-audio-levels" => audioTab,
            "settings-phone-cache" or "settings-cache-sources" or "settings-customer-cache" or "number-diagnostics" => cacheTab,
            "settings-phone-matching" or "settings-auto-answer" or "settings-call-window" => phoneHandlingTab,
            "settings-appearance" or "settings-customer-view" or "settings-customer-charts" => appearanceTab,
            "settings-mail" => mailTab, _ => generalTab
        };
        if (id.StartsWith("settings-sip", StringComparison.Ordinal))
            sipPages.SelectedTabPage = id == "settings-sip-advanced" ? sipAdvanced : sipStandard;
        if (id is "settings-audio" or "settings-audio-levels") audioPages.SelectedTabPage = id == "settings-audio-levels" ? audioLevelsTab : audioDevicesTab;
        if (id is "settings-phone-cache" or "settings-cache-sources" or "settings-customer-cache" or "number-diagnostics")
            cachePages.SelectedTabPage = id switch
            {
                "number-diagnostics" => diagnosticsTab,
                "settings-customer-cache" => businessCacheTab,
                _ => cacheSourcesTab
            };
        if (id is "settings-phone-matching" or "settings-auto-answer" or "settings-call-window")
            phoneHandlingPages.SelectedTabPage = id switch
            {
                "settings-phone-matching" => matchingTab,
                "settings-auto-answer" => autoAnswerTab,
                _ => callWindowTab
            };
        if (tabs.SelectedTabPage == generalTab)
        {
            if (id == "settings-logging") generalScroll.ScrollControlIntoView(logDirectoryEdit);
            else generalScroll.AutoScrollPosition = id == "settings-com"
                ? new Point(0, generalScroll.AutoScrollMinSize.Height) : Point.Empty;
        }
        if (tabs.SelectedTabPage == appearanceTab)
            appearancePages.SelectedTabPage = id switch
            {
                "settings-customer-view" => customerViewTab,
                "settings-customer-charts" => chartPreferencesTab,
                _ => displayPreferencesTab
            };
    }
    internal void SelectMailTab() => tabs.SelectedTabPage = mailTab;
    internal DevExpress.XtraTab.XtraTabControl SettingsTabs => tabs;
    private async Task ActivatePluginAsync(string id, CancellationToken token)
    {
        if (_workspace?.Plugins is not Interfaces.Plugins.IProductPluginSelection selection) return;
        RequireCleanPluginDraft();
        saveButton.Enabled = importButton.Enabled = exportButton.Enabled = false;
        foreach (DevExpress.XtraTab.XtraTabPage tab in tabs.TabPages) tab.PageEnabled = ReferenceEquals(tab, pluginTab);
        functionPluginsTab.PageEnabled = false;
        var switchPrepared = false;
        try
        {
            if (_operation is not null) await _operation.StopAsync();
            await ClosePluginConnectionEditorAsync();
            if (_beforePluginSwitch is not null) await _beforePluginSwitch();
            switchPrepared = true;
            await _workspace.Companies.SelectAsync(null);
            await selection.SwitchAsync(id, token);
            var previous = _snapshot!;
            await _workspace.Settings.SaveAsync(previous.Options with { User = previous.Options.User with { ActivePluginId = id } }, previous, token);
            _snapshot = await _workspace.Settings.LoadAsync(token);
            ApplyPluginConnectionSnapshot(_snapshot);
            await LoadPluginConnectionEditorAsync(token);
        }
        finally
        {
            _operation?.Dispose(); _operation = new PageOperation(this, ReportSettingsNotice);
            _cacheCompanies.Clear(); BindCompanyRows(); ClearMatchingProfile();
            saveButton.Enabled = importButton.Enabled = exportButton.Enabled = true;
            foreach (DevExpress.XtraTab.XtraTabPage tab in tabs.TabPages) tab.PageEnabled = true;
            functionPluginsTab.PageEnabled = true;
            UpdateCachePages(_workspace);
            if (switchPrepared && _afterPluginSwitch is not null) await _afterPluginSwitch();
        }
    }
    private void DisposePage()
    {
        _audioStopped = true;
        StopAudioDeviceChanges();
        _audioDeviceLifetime.Dispose();
        StopAudioMeters();
        passwordEdit.Text = "";
        _operation?.Dispose();
        _ringtoneOperation?.Dispose();
        _fontPreview?.Dispose();
        if (_workspace?.Telephony is not null) _workspace.Telephony.RegistrationChanged -= SipRegistration_Changed;
        if (!_sipUiLifetime.IsCancellationRequested) { _sipUiLifetime.Cancel(); _sipUiLifetime.Dispose(); }
        _state?.Save(cacheView, CacheGridLayoutKey);
    }

    internal void ConfigureLayoutPersistence(AppUiState? state)
    {
        _state = state;
        _state?.Restore(cacheView, CacheGridLayoutKey);
        state?.AttachTabs(tabs, "Settings", () => !_stoppingTabs);
        state?.AttachTabs(appearancePages, "Settings.Appearance");
        state?.AttachTabs(pluginPages, "Settings.Plugins");
        state?.AttachTabs(sipPages, "Settings.Sip");
        state?.AttachTabs(audioPages, "Settings.Audio");
        state?.AttachTabs(speechProviderPages, "Settings.Audio.Cloud");
        state?.AttachTabs(cachePages, "Settings.PhoneCache");
        state?.AttachTabs(phoneHandlingPages, "Settings.PhoneHandling");
        pluginPage.ConfigureLayoutPersistence(state);
        functionPluginsPage.ConfigureLayoutPersistence(state);
        numberDiagnosticsPage.ConfigureLayoutPersistence(state);
        mailSettingsPage.ConfigureLayoutPersistence(state);
    }

    internal void RestoreSettingsTab() => _state?.RestoreTab(tabs, "Settings");

    internal void RememberSettingsTab()
    {
        var page = tabs.SelectedTabPage;
        if (page is not { PageVisible: true, PageEnabled: true }) return;
        _state?.SaveTab("Settings", page.Name);
        if (page == appearanceTab) _state?.SaveTab("Settings.Appearance", appearancePages.SelectedTabPage?.Name);
        if (page == pluginTab) _state?.SaveTab("Settings.Plugins", pluginPages.SelectedTabPage?.Name);
        if (page == sipTab) _state?.SaveTab("Settings.Sip", sipPages.SelectedTabPage?.Name);
        if (page == audioTab) _state?.SaveTab("Settings.Audio", audioPages.SelectedTabPage?.Name);
        if (page == audioTab && audioPages.SelectedTabPage == speechCloudTab)
            _state?.SaveTab("Settings.Audio.Cloud", speechProviderPages.SelectedTabPage?.Name);
        if (page == cacheTab) _state?.SaveTab("Settings.PhoneCache", cachePages.SelectedTabPage?.Name);
        if (page == phoneHandlingTab) _state?.SaveTab("Settings.PhoneHandling", phoneHandlingPages.SelectedTabPage?.Name);
    }

    internal void Apply(ConfigurationSnapshot snapshot)
    {
        mailSettingsPage.Apply(snapshot.Options.MailAccounts, snapshot.Options.Companies);
        mailSettingsPage.ApplyCache(snapshot.Options.MailCache);
        _snapshot = snapshot;
        ApplyPluginConnectionSnapshot(snapshot);
        var options = snapshot.Options;
        ApplyTypographySettings(options.User);
        ApplyChartPreferences(options.User.ChartPreferences);
        notificationsEdit.Checked = options.User.ShowCallNotifications;
        callerWindowAttentionEdit.SelectedIndex = (int)options.User.CallerWindowAttention;
        mainWindowAttentionEdit.SelectedIndex = (int)options.User.MainWindowAttention;
        reuseCallDialogEdit.Checked = options.User.ReuseCallDialog;
        incomingCallToastEdit.Checked = options.User.ShowIncomingCallToasts;
        recentDialNumberCountEdit.Value = options.User.RecentDialNumberCount;
        showToolTipsEdit.Checked = options.User.ShowToolTips;
        callTabTitleEdit.Text = options.User.CallTabTitle;
        customerStartViewEdit.EditValue = options.User.CustomerStartView;
        customerViewArrowNavigationEdit.Checked = options.User.UseCustomerViewArrowNavigation;
        customerListSearchEdit.Checked = options.User.ShowCustomerListSearch;
        customerTagsEdit.Checked = options.User.ShowCustomerTags;
        orderHistoryMonthsEdit.Value = options.User.OrderHistoryMonths;
        orderNewestFirstEdit.Checked = options.User.OrdersNewestFirst;
        topArticlesEdit.Checked = options.User.ShowTopArticles;
        subscriptionTemplatesEdit.Checked = options.User.ShowSubscriptionTemplates;
        subscriptionTemplatesEdit.Visible = _workspace?.Application.ProductLine == "Pro";
        partyBusinessCacheEdit.Value = options.User.PartyBusinessCacheMinutes;
        partyBusinessCacheLabel.Visible = partyBusinessCacheEdit.Visible = partyBusinessCachePreset.Visible =
            _workspace?.Application.ProductLine == "Pro";
        CallTabTitle_Changed(this, EventArgs.Empty);
        minimizedEdit.Checked = options.User.StartMinimized;
        comTelephonyEdit.Checked = options.User.AllowComTelephony;
        comIncomingCallsEdit.Checked = options.User.AllowComIncomingCalls;
        loggingEnabledEdit.Checked = options.User.LoggingEnabled;
        logLevelEdit.SelectedIndex = (int)options.User.LogLevel;
        logDirectoryEdit.Text = options.User.LogDirectory ?? _workspace?.Paths.LogsDirectory ?? "";
        showWindowHotkeyEdit.Hotkey = ParseHotkey(options.User.ShowWindowHotkey);
        showWindowHotkeyTrayEdit.Checked = options.User.ShowWindowHotkeyMinimizesToTray;
        dialHotkeyEdit.Hotkey = ParseHotkey(options.User.DialHotkey);
        callerLookupHotkeyEdit.Hotkey = ParseHotkey(options.User.CallerLookupHotkey);
        historyHotkeyEdit.Hotkey = ParseHotkey(options.User.HistoryHotkey);
        muteMicrophoneHotkeyEdit.Hotkey = ParseHotkey(options.User.MuteMicrophoneHotkey);
        ApplySipProfiles(options);
        _loadedSipDraft = SerializeSipDraft(ReadSipProfiles(options));
        autoAnswerRings.Value = options.IncomingCalls.RingsBeforeAnswer;
        autoAnswerRegion.Text = options.IncomingCalls.DefaultRegion;
        autoAnswerPatterns.Text = string.Join(Environment.NewLine, options.IncomingCalls.CallerPatterns);
        ApplyDatabase(options.Database);
        micVolumeSlider.Value = options.Devices.MicrophoneVolumePercent;
        playVolumeSlider.Value = options.Devices.PlaybackVolumePercent;
        ringVolumeSlider.Value = options.Devices.RingVolumePercent;
        captureBufferEdit.Value = options.Devices.CaptureBufferMilliseconds;
        playbackBufferEdit.Value = options.Devices.PlaybackBufferMilliseconds;
        rtpStartBufferEdit.EditValue = options.Devices.RtpStartBufferMilliseconds;
        mutedEdit.Checked = options.Devices.MicrophoneMuted;
        automaticRecordingEdit.Checked = options.Devices.RecordConnectedCallsAutomatically;
        confirmManualRecordingConsentEdit.Checked = options.Devices.ConfirmManualRecordingConsent;
        saveRecordingOnCallEndEdit.Checked = options.Devices.SaveRecordingOnCallEnd;
        deleteWaveAfterConversionEdit.Checked = options.Devices.DeleteWaveAfterConversion;
        recordingFormatEdit.SelectedIndex = (int)options.GetRecordingOutput().Format - 1;
        ApplyRecordingStorage(options.RecordingStorage);
        recordingSourceEdit.SelectedIndex = (int)options.Devices.RecordingReceiveSource;
        ApplyAudioDevices(options.Devices);
        ApplyAnnouncementCloud(options.Devices.Announcements.Cloud);
        ApplyAnnouncementVoice(options.Devices.Announcements);
        var known = _cacheCompanies.Select(row => row.Key).ToHashSet();
        _cacheCompanies.AddRange(options.Companies.Where(company => !known.Contains(company.Company))
            .Select(company => new CacheCompanyRow(company.Company, company.DisplayName ?? "Gespeicherter Mandant", company.IncludeInPhoneCache, false)));
        foreach (var row in _cacheCompanies) row.Selected = options.FindCompanySettings(row.Key)?.IncludeInPhoneCache == true;
        BindCompanyRows();
        ReportSettingsNotice(snapshot.FileFound ? WawiCallPro.Utilities.Operations.OperationEvent.SettingsLoaded : WawiCallPro.Utilities.Operations.OperationEvent.SettingsDefaultsLoaded);
    }

    internal ApplicationOptions ReadOptions() => ReadOptions(includePluginDraft: true);

    private ApplicationOptions ReadOptions(bool includePluginDraft)
    {
        sipProperties.CloseEditor();
        var old = _snapshot!.Options;
        var previousOutput = old.GetRecordingOutput();
        var selectedFormat = (WawiCallPro.Database.Contracts.RecordingArtifactFormat)(recordingFormatEdit.SelectedIndex + 1);
        var output = selectedFormat == previousOutput.Format ? previousOutput
            : new RecordingOutputSettings(selectedFormat, recordingFormatEdit.SelectedIndex == 0 ? null : DateTimeOffset.UtcNow);
        var options = old with
        {
            User = ReadTypographySettings(old.User) with { LoggingEnabled = loggingEnabledEdit.Checked, ShowCallNotifications = notificationsEdit.Checked, StartMinimized = minimizedEdit.Checked,
                CallerWindowAttention = (IncomingWindowAttention)callerWindowAttentionEdit.SelectedIndex,
                MainWindowAttention = (IncomingWindowAttention)mainWindowAttentionEdit.SelectedIndex,
                ShowToolTips = showToolTipsEdit.Checked,
                CallTabTitle = callTabTitleEdit.Text.Trim(),
                CustomerStartView = customerStartViewEdit.EditValue is CustomerStartView startView ? startView : old.User.CustomerStartView,
                UseCustomerViewArrowNavigation = customerViewArrowNavigationEdit.Checked,
                ShowCustomerListSearch = customerListSearchEdit.Checked,
                ShowCustomerTags = customerTagsEdit.Checked,
                OrderHistoryMonths = decimal.ToInt32(orderHistoryMonthsEdit.Value),
                OrdersNewestFirst = orderNewestFirstEdit.Checked,
                ShowTopArticles = topArticlesEdit.Checked,
                ShowSubscriptionTemplates = subscriptionTemplatesEdit.Checked,
                PartyBusinessCacheMinutes = decimal.ToInt32(partyBusinessCacheEdit.Value),
                ChartPreferences = ReadChartPreferences(),
                AllowComTelephony = comTelephonyEdit.Checked,
                AllowComIncomingCalls = comIncomingCallsEdit.Checked,
                ReuseCallDialog = reuseCallDialogEdit.Checked,
                ShowIncomingCallToasts = incomingCallToastEdit.Checked,
                RecentDialNumberCount = (int)recentDialNumberCountEdit.Value,
                LogLevel = (Microsoft.Extensions.Logging.LogLevel)logLevelEdit.SelectedIndex,
                LogDirectory = string.IsNullOrWhiteSpace(logDirectoryEdit.Text) || logDirectoryEdit.Text.Trim() == _workspace?.Paths.LogsDirectory ? null : logDirectoryEdit.Text.Trim(),
                ShowWindowHotkey = ReadHotkey(showWindowHotkeyEdit),
                ShowWindowHotkeyMinimizesToTray = showWindowHotkeyTrayEdit.Checked,
                DialHotkey = ReadHotkey(dialHotkeyEdit),
                CallerLookupHotkey = ReadHotkey(callerLookupHotkeyEdit),
                HistoryHotkey = ReadHotkey(historyHotkeyEdit),
                MuteMicrophoneHotkey = ReadHotkey(muteMicrophoneHotkeyEdit) },
            Devices = old.Devices with { MicrophoneVolumePercent = micVolumeSlider.Value,
                PlaybackVolumePercent = playVolumeSlider.Value, RingVolumePercent = ringVolumeSlider.Value, MicrophoneMuted = mutedEdit.Checked,
                CaptureBufferMilliseconds = decimal.ToInt32(captureBufferEdit.Value),
                PlaybackBufferMilliseconds = decimal.ToInt32(playbackBufferEdit.Value),
                RtpStartBufferMilliseconds = (int)rtpStartBufferEdit.EditValue,
                RecordConnectedCallsAutomatically = automaticRecordingEdit.Checked,
                ConfirmManualRecordingConsent = confirmManualRecordingConsentEdit.Checked,
                SaveRecordingOnCallEnd = saveRecordingOnCallEndEdit.Checked,
                DeleteWaveAfterConversion = deleteWaveAfterConversionEdit.Checked,
                RecordingReceiveSource = (RecordingReceiveSource)recordingSourceEdit.SelectedIndex, CaptureDeviceId = ReadDevice(captureDeviceEdit), PlaybackDeviceId = ReadDevice(playbackDeviceEdit), RingDeviceId = ReadDevice(ringDeviceEdit),
                CaptureDeviceName = ReadDeviceName(captureDeviceEdit), PlaybackDeviceName = ReadDeviceName(playbackDeviceEdit), RingDeviceName = ReadDeviceName(ringDeviceEdit),
                WindowsRingtoneFile = SelectedWindowsRingtone, CustomRingtonePath = SelectedCustomRingtone,
                Announcements = old.Devices.Announcements with
                {
                    Cloud = ReadAnnouncementCloud(old.Devices.Announcements.Cloud),
                    SpeechProvider = StandardAnnouncementProvider,
                    VoiceId = StandardAnnouncementVoice
                } },
            RecordingOutput = output,
            IncomingCalls = new IncomingCallSettings
            {
                RingsBeforeAnswer = decimal.ToInt32(autoAnswerRings.Value),
                DefaultRegion = autoAnswerRegion.Text.Trim().ToUpperInvariant(),
                CallerPatterns = autoAnswerPatterns.Text.Split(['\r', '\n'],
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToImmutableArray()
            },
            RecordingStorage = ReadRecordingStorage(old.RecordingStorage),
            AutomaticMp3 = new(),
            Companies = ReadCompanySettings(old),
            MailAccounts = mailSettingsPage.ReadAccounts(),
            MailCache = mailSettingsPage.ReadCache()
        };
        var draft = ReadSipProfiles(options);
        return includePluginDraft ? ApplyPluginConnectionDraft(draft) : draft;
    }

    internal bool HasUnsavedChanges()
    {
        if (_workspace is null || _snapshot is null) return false;
        if (HasPluginDraft || ReadMatchingDraft() is not null
            || _autoStartState is { CanChange: true } autoStart && autoStartEdit.Checked != autoStart.Enabled
            || passwordEdit.Text.Length != 0 || speechAzureKeyEdit.Text.Trim().Length != 0
            || speechDeepLKeyEdit.Text.Trim().Length != 0 || mailSettingsPage.HasPendingSecret)
            return true;

        try
        {
            var draft = ReadOptions(includePluginDraft: false);
            return !_loadedSipDraft.AsSpan().SequenceEqual(SerializeSipDraft(draft))
                || !SerializeGeneralDraft(_snapshot.Options).AsSpan().SequenceEqual(SerializeGeneralDraft(draft));
        }
        catch (Exception)
        {
            // Invalid input is still a draft. Saving it will use the usual validation path.
            return true;
        }
    }

    private static byte[] SerializeSipDraft(ApplicationOptions options) =>
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { options.SipAccount, options.SipProfiles, options.ActiveSipProfileId });

    private byte[] SerializeGeneralDraft(ApplicationOptions options) =>
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            options.User,
            Devices = options.Devices with
            {
                CaptureDeviceId = AudioDevicePreference.Find(_audioCatalog?.Capture ?? [], options.Devices.CaptureDeviceId,
                    options.Devices.CaptureDeviceName)?.Id ?? options.Devices.CaptureDeviceId,
                PlaybackDeviceId = AudioDevicePreference.Find(_audioCatalog?.Playback ?? [], options.Devices.PlaybackDeviceId,
                    options.Devices.PlaybackDeviceName)?.Id ?? options.Devices.PlaybackDeviceId,
                RingDeviceId = AudioDevicePreference.Find(_audioCatalog?.Playback ?? [], options.Devices.RingDeviceId,
                    options.Devices.RingDeviceName)?.Id ?? options.Devices.RingDeviceId,
                CaptureDeviceName = null, PlaybackDeviceName = null, RingDeviceName = null
            },
            options.IncomingCalls,
            RecordingFormat = options.GetRecordingOutput().Format,
            options.RecordingStorage,
            Companies = options.Companies.Select(company => company with { DisplayName = null }),
            MailAccounts = options.MailAccounts.Select(account => account with
            {
                FolderIds = account.FolderIds.Order(StringComparer.Ordinal).ToImmutableArray(),
                FolderNames = ImmutableDictionary<string, string>.Empty
            }),
            options.MailCache
        });

    private static Keys ParseHotkey(string? value) =>
        HotkeyCaptureEdit.TryParseHotkey(value, out var hotkey) ? hotkey : Keys.None;

    private static string? ReadHotkey(HotkeyCaptureEdit editor) =>
        editor.Hotkey == Keys.None ? null : HotkeyCaptureEdit.SerializeHotkey(editor.Hotkey);

    private void Hotkey_CustomDisplayText(object? sender, DevExpress.XtraEditors.Controls.CustomDisplayTextEventArgs e)
    {
        if (string.IsNullOrEmpty(e.DisplayText)) e.DisplayText = "Deaktiviert";
    }

    internal bool TryCaptureRegisteredHotkey(string? value)
    {
        HotkeyCaptureEdit[] editors = [showWindowHotkeyEdit, dialHotkeyEdit, callerLookupHotkeyEdit,
            historyHotkeyEdit, muteMicrophoneHotkeyEdit];
        var editor = editors.FirstOrDefault(candidate => candidate.ContainsFocus);
        if (editor is null || !HotkeyCaptureEdit.TryParseHotkey(value, out var hotkey)) return false;
        editor.Hotkey = hotkey;
        return true;
    }

    private ImmutableArray<CompanySettings> ReadCompanySettings(ApplicationOptions old)
    {
        cacheView.CloseEditor();
        cacheView.UpdateCurrentRow();
        var settings = old.Companies.ToDictionary(item => item.Company);
        foreach (var row in _cacheCompanies)
        {
            if (settings.TryGetValue(row.Key, out var existing)) settings[row.Key] = existing with { IncludeInPhoneCache = row.Selected, DisplayName = row.FromSource ? row.Mandant : existing.DisplayName };
            else if (row.Selected) settings.Add(row.Key, new CompanySettings { Company = row.Key, IncludeInPhoneCache = true, DisplayName = row.Mandant });
        }
        return settings.Values.ToImmutableArray();
    }

    private async void LoadCompanies_Click(object? sender, EventArgs e)
    {
        if (_operation is null) return;
        await _operation.RunAsync(async token =>
        {
            using var loading = LoadingIndicator.Show(cacheGrid);
            var companies = await _workspace!.Directory.GetCompaniesAsync(token);
            var selection = _cacheCompanies.ToDictionary(row => row.Key, row => row.Selected);
            var missing = _cacheCompanies.Where(row => !companies.Any(company => company.Key == row.Key))
                .Select(row => new CacheCompanyRow(row.Key, row.Mandant, row.Selected, false) { CacheStatus = row.CacheStatus }).ToArray();
            _cacheCompanies = companies.Select(company => new CacheCompanyRow(company.Key, company.DisplayName,
                selection.TryGetValue(company.Key, out var selected) ? selected : _snapshot!.Options.FindCompanySettings(company.Key)?.IncludeInPhoneCache == true)).Concat(missing).ToList();
            BindCompanyRows();
            ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsCompaniesLoaded);
        });
    }

    private void BindCompanyRows()
    {
        cacheGrid.DataSource = _cacheCompanies;
        cacheGrid.RefreshDataSource();
        BindMatchingCompanies();
    }

    internal bool HasLoadedSettings => _workspace is null || _settingsLoaded;
    internal Task ReloadAsync() => _operation?.RunAsync(async token =>
    {
        RequireCleanPluginDraft();
        var workspace = _workspace!;
        var snapshot = await Task.Run(() => workspace.Settings.LoadAsync(token), token);
        token.ThrowIfCancellationRequested();
        Apply(snapshot);
        LoadAutoStart();
        var initial = _initialBindingPending;
        var catalog = Task.CompletedTask;
        if (initial)
        {
            _initialBindingPending = false;
            UpdateCachePages(workspace);
            tabs.Enabled = true;
            catalog = pluginPage.RefreshCatalogAsync(token);
        }
        try
        {
            await Task.WhenAll(catalog, LoadAudioDevicesAsync(token), LoadPluginConnectionEditorAsync(token), functionPluginsPage.LoadAsync(token));
            token.ThrowIfCancellationRequested();
            _settingsLoaded = true;
        }
        finally
        {
            if (initial && !IsDisposed && !token.IsCancellationRequested)
                saveButton.Enabled = importButton.Enabled = exportButton.Enabled = true;
        }
    }) ?? Task.CompletedTask;
    private async Task ReloadMailSettingsAsync(CancellationToken token)
    {
        var next = await _workspace!.Settings.LoadAsync(token);
        // Refresh mail state without silently accepting concurrent edits to the other open settings tabs.
        var previousGeneral = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_snapshot!.Options with { MailAccounts = [], MailCache = new() });
        var nextGeneral = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(next.Options with { MailAccounts = [], MailCache = new() });
        if (!previousGeneral.AsSpan().SequenceEqual(nextGeneral)) throw new WawiCallPro.Interfaces.Office.MailException(Interfaces.Office.MailFailure.Conflict);
        _snapshot = next;
        mailSettingsPage.Apply(_snapshot.Options.MailAccounts, _snapshot.Options.Companies);
        mailSettingsPage.ApplyCache(_snapshot.Options.MailCache);
    }
    private async Task SaveMailSettingsAsync(CancellationToken token)
    {
        var options = _snapshot!.Options with { MailAccounts = mailSettingsPage.ReadAccounts(), MailCache = mailSettingsPage.ReadCache() };
        await _workspace!.Settings.SaveAsync(options, _snapshot, token);
        await ReloadMailSettingsAsync(token);
    }
    private void LoadAutoStart()
    {
        if (_workspace is null) return;
        _autoStartState = _workspace.AutoStart.Read();
        autoStartEdit.Checked = _autoStartState.Enabled;
        autoStartEdit.Enabled = _autoStartState.CanChange;
        autoStartEdit.ErrorText = _autoStartState.CanChange ? "" : _autoStartState.Status;
    }

    private sealed class CacheCompanyRow(CompanyKey key, string mandant, bool selected, bool fromSource = true)
    {
        [Browsable(false)] public CompanyKey Key { get; } = key;
        [Browsable(false)] public bool FromSource { get; } = fromSource;
        public string Mandant { get; } = mandant;
        public bool Selected { get; set; } = selected;
        public string CacheStatus { get; set; } = "Status nicht geprüft";
    }

    internal async Task SaveAsync(CancellationToken token)
    {
        sipContainer.Enabled = false;
        try
        {
            var startWithWindows = autoStartEdit.Checked;
            if (_pluginSettings is not null) await _pluginSettings.ValidateAsync(token);
            var publishCompany = _pluginPageContext?.HasSelectionChanges == true;
            var company = _pluginPageContext is null ? null : await _pluginPageContext.ValidateSelectionAsync(token);
            var options = ReadOptions();
            await ValidateRecordingDestinationAsync(options.RecordingStorage, token);
            await _workspace!.Settings.SaveAsync(options, _snapshot!, token);
            if (options.User.RecentDialNumberCount < _snapshot!.Options.User.RecentDialNumberCount)
                _state?.TrimRecentDialNumbers(_workspace.Secrets, options.User.RecentDialNumberCount);
            AppToolTips.SetEnabled(options.User.ShowToolTips);
            CallTabTitleSaved?.Invoke(this, EventArgs.Empty);
            Apply(await _workspace.Settings.LoadAsync(token));
            if (publishCompany) await _workspace.Companies.SelectAsync(company);
            if (_autoStartState is { CanChange: true } && startWithWindows != _autoStartState.Enabled)
            {
                token.ThrowIfCancellationRequested();
                try { _autoStartState = _workspace.AutoStart.Set(startWithWindows, _autoStartState); }
                catch (AutoStartException exception)
                {
                    autoStartEdit.ErrorText = exception.Message;
                    throw new AutoStartException("Allgemeine Einstellungen gespeichert. " + exception.Message);
                }
                LoadAutoStart();
            }
            ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsSaved);
        }
        finally { if (!IsDisposed) sipContainer.Enabled = true; }
    }

    private async void Save_Click(object? sender, EventArgs e)
    {
        if (await SaveForCloseAsync()) SaveCompleted?.Invoke(this, EventArgs.Empty);
    }

    internal async Task<bool> SaveForCloseAsync()
    {
        if (_operation is null || _operation.IsRunning) return false;
        var saved = false;
        await _operation.RunAsync(async token =>
        {
            await SaveAndOfferRestartAsync(() => XtraMessageBox.Show(FindForm(),
            "Die geänderten Startoptionen wurden gespeichert. Möchten Sie WawiCallPro jetzt neu starten?",
            "Neustart erforderlich", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes, token);
            saved = true;
        });
        return saved;
    }
    private void Cancel_Click(object? sender, EventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void LoggingEnabled_Changed(object? sender, EventArgs e) => logLevelEdit.Enabled = logDirectoryEdit.Enabled = logDirectoryBrowseButton.Enabled = loggingEnabledEdit.Checked;

    private void LogDirectoryBrowse_Click(object? sender, EventArgs e)
    {
        var owner = (Control?)FindForm() ?? this;
        using var waiting = new UiWaitCursor(owner);
        try
        {
            using var dialog = new XtraFolderBrowserDialog
            {
                Title = "Log-Verzeichnis auswählen",
                SelectedPath = logDirectoryEdit.Text,
                StartPosition = FormStartPosition.CenterParent
            };
            if (dialog.ShowDialog(owner) == DialogResult.OK) logDirectoryEdit.Text = dialog.SelectedPath;
        }
        catch (Exception) { ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsValidationFailed); }
    }
    internal async Task SaveAndOfferRestartAsync(Func<bool> confirm, CancellationToken token)
    {
        var previous = _snapshot!.Options;
        await SaveAsync(token);
        if (ReadMatchingDraft() is { } matching) await SaveMatchingDraftAsync(matching, token);
        var saved = _snapshot.Options;
        var running = _workspace!.Configuration.Current.Options;
        var restartNeeded = RestartSettingsDiffer(saved.User, running.User) || saved.RecordingStorage != running.RecordingStorage;
        if (restartNeeded)
            ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsRestartRequired);
        if ((RestartSettingsDiffer(saved.User, previous.User) || saved.RecordingStorage != previous.RecordingStorage) && restartNeeded && confirm())
            RestartRequested?.Invoke(this, EventArgs.Empty);
    }
    private static bool RestartSettingsDiffer(UserSettings first, UserSettings second) =>
        first.FontFamily != second.FontFamily || first.FontSize != second.FontSize || first.UiFontConfigured != second.UiFontConfigured
        || first.ShowWindowHotkey != second.ShowWindowHotkey || first.DialHotkey != second.DialHotkey
        || first.CallerLookupHotkey != second.CallerLookupHotkey || first.HistoryHotkey != second.HistoryHotkey
        || first.MuteMicrophoneHotkey != second.MuteMicrophoneHotkey;

    internal event EventHandler? CallTabTitleSaved;

    private void CallTabTitle_Changed(object? sender, EventArgs e)
    {
        var pattern = callTabTitleEdit.Text.Trim();
        callTabTitleEdit.ErrorText = CallTabTitlePattern.IsValid(pattern) ? "" : CallTabTitlePattern.ValidationMessage;
    }

    private void CallTabTitleReset_Click(object? sender, EventArgs e) => callTabTitleEdit.Text = CallTabTitlePattern.Default;

    private void PartyBusinessCachePreset_Click(object? sender, EventArgs e) =>
        partyBusinessCacheEdit.Value = WawiCallPro.Interfaces.Plugins.PartyBusinessCachePolicy.SuggestedMinutes;

    private async void RefreshCache_Click(object? sender, EventArgs e)
    {
        if (_operation is null || _operation.IsRunning) return;
        await _operation.RunAsync(async stopping =>
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            using var loading = WawiCallPro.Plugin.Windows.LoadingIndicator.Show(cacheGrid);
            _cacheCancellation = cancellation;
            SetCacheBusy(true);
            try
            {
                await SaveAsync(cancellation.Token);
                ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsCacheUpdating);
                var result = await _workspace!.PhoneCache.RefreshAsync(cancellationToken: cancellation.Token);
                foreach (var row in _cacheCompanies)
                    if (result.Companies.FirstOrDefault(company => company.Company == row.Key) is { } company)
                        row.CacheStatus = DescribeCacheResult(company);
                cacheGrid.RefreshDataSource();
                ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsCacheUpdated);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsCancelled);
            }
            finally
            {
                _cacheCancellation = null;
                SetCacheBusy(false);
            }
        });
    }

    private void CancelCache_Click(object? sender, EventArgs e) => _cacheCancellation?.Cancel();

    private void SetCacheBusy(bool busy)
    {
        refreshCacheButton.Enabled = loadCompaniesButton.Enabled = saveButton.Enabled = cacheGrid.Enabled = !busy;
        cancelCacheButton.Enabled = busy;
        matchingLayout.Enabled = !busy;
    }

    private static string DescribeCacheResult(PhoneCacheCompanyResult company) => company.State switch
    {
        PhoneCacheRefreshState.Updated => $"{company.PhoneCount} Nummern ({company.UnresolvedPhoneCount} nicht zuordenbar)",
        PhoneCacheRefreshState.NotAuthorized => "Nicht berechtigt oder nicht verfügbar",
        PhoneCacheRefreshState.SelectionChanged => "Einstellungen geändert; bisheriger Cache erhalten",
        _ => company.Failure switch
        {
            PhoneCacheRefreshFailure.Conflict => "Zwischenzeitlich geändert; bitte erneut aktualisieren",
            PhoneCacheRefreshFailure.StorageUnavailable => "Speichern fehlgeschlagen; bisheriger Cache erhalten",
            PhoneCacheRefreshFailure.Unsupported => "Vom Plugin nicht unterstützt",
            _ => "Abruf fehlgeschlagen; bisheriger Cache erhalten"
        }
    };
}
