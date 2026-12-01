using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WawiCallPro.Core.Threading;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Operations;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.Utilities.Tests;

[TestClass]
public sealed class SettingsVersionTests
{
    [TestMethod]
    public async Task RecordingArchiveSwitchWaitsForOtherHostsAndPreservesTheSource()
    {
        using var directory = new SettingsDirectory();
        var paths = new WawiCallPro.Utilities.Operations.ApplicationPaths(directory.Location);
        var destination = Path.Combine(directory.Path, "new-archive");
        var relative = Path.Combine("subfolder", "aufnahme.wav");
        var oldFile = Path.Combine(paths.RecordingsDirectory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(oldFile)!);
        await File.WriteAllTextAsync(oldFile, "original");

        using (var runningArchive = NewArchive(paths, directory.Store))
        {
            var running = new ApplicationConfigurationService(directory.Store, new(paths), runningArchive);
            await running.StartAsync(CancellationToken.None);
            var snapshot = await directory.Store.LoadAsync();
            await directory.Store.SaveAsync(snapshot.Options with { RecordingStorage = new() { PendingDirectory = destination } }, snapshot);

            var concurrentPaths = new WawiCallPro.Utilities.Operations.ApplicationPaths(directory.Location);
            using var concurrentArchive = NewArchive(concurrentPaths, directory.Store);
            var concurrent = new ApplicationConfigurationService(directory.Store, new(concurrentPaths), concurrentArchive);
            await concurrent.StartAsync(CancellationToken.None);
            Assert.AreEqual(paths.DefaultRecordingsDirectory, concurrentPaths.RecordingsDirectory);
            Assert.AreEqual(destination, concurrent.Current.Options.RecordingStorage.PendingDirectory);
            Assert.IsFalse(Directory.Exists(destination));
            await concurrent.StopAsync(CancellationToken.None);
            await running.StopAsync(CancellationToken.None);
        }

        var migratedPaths = new WawiCallPro.Utilities.Operations.ApplicationPaths(directory.Location);
        using var migratedArchive = NewArchive(migratedPaths, directory.Store);
        var migrated = new ApplicationConfigurationService(directory.Store, new(migratedPaths), migratedArchive);
        await migrated.StartAsync(CancellationToken.None);
        Assert.AreEqual(destination, migratedPaths.RecordingsDirectory);
        Assert.IsNull(migrated.Current.Options.RecordingStorage.PendingDirectory);
        Assert.AreEqual("original", await File.ReadAllTextAsync(migratedPaths.ResolveRecordingPath(relative)));
        Assert.AreEqual("original", await File.ReadAllTextAsync(oldFile));
        await migrated.StopAsync(CancellationToken.None);
    }

    [TestMethod]
    public async Task SkippingArchiveCopyStartsWithOldRootAndResumesVerifiedFiles()
    {
        using var directory = new SettingsDirectory();
        var paths = new ApplicationPaths(directory.Location);
        var destination = Path.Combine(directory.Path, "new-archive");
        Directory.CreateDirectory(paths.RecordingsDirectory);
        foreach (var file in new[] { "first.wav", "second.wav" })
            await File.WriteAllTextAsync(paths.ResolveRecordingPath(file), file);
        var snapshot = await directory.Store.LoadAsync();
        await directory.Store.SaveAsync(snapshot.Options with { RecordingStorage = new() { PendingDirectory = destination } }, snapshot);

        var logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<RecordingArchive>.Instance;
        var progress = new ArchiveProgress(skipAfterFirst: true);
        using (var archive = new RecordingArchive(paths, directory.Store, logger, new(), progress))
        {
            var started = await archive.OpenAsync(default);
            Assert.AreEqual(destination, started.Options.RecordingStorage.PendingDirectory);
            Assert.AreEqual(paths.DefaultRecordingsDirectory, paths.RecordingsDirectory);
            CollectionAssert.AreEqual(new[] { (0, 2), (1, 2) }, progress.Reports.ToArray());
            Assert.IsTrue(progress.Stopped);
        }

        var copied = Directory.EnumerateFiles(destination, "*.wav").Single();
        var preservedWriteTime = new DateTime(2024, 1, 2, 3, 4, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(copied, preservedWriteTime);
        using var existing = File.Open(copied, FileMode.Open, FileAccess.Read, FileShare.Read);
        var resumed = new ArchiveProgress(skipAfterFirst: false);
        using var next = new RecordingArchive(paths, directory.Store, logger, new(), resumed);
        var switched = await next.OpenAsync(default);
        Assert.IsNull(switched.Options.RecordingStorage.PendingDirectory);
        Assert.AreEqual(destination, paths.RecordingsDirectory);
        Assert.AreEqual(preservedWriteTime, File.GetLastWriteTimeUtc(copied));
        Assert.HasCount(2, Directory.GetFiles(destination, "*.wav"));
        Assert.HasCount(2, Directory.GetFiles(paths.DefaultRecordingsDirectory, "*.wav"));
        CollectionAssert.AreEqual(new[] { (0, 2), (1, 2), (2, 2) }, resumed.Reports.ToArray());
    }

    private sealed class ArchiveProgress(bool skipAfterFirst) : IRecordingArchiveTransferProgress
    {
        private Action? _skip;
        internal List<(int, int)> Reports { get; } = [];
        internal bool Stopped { get; private set; }
        public Task<bool> StartAsync(Action skip, UserSettings settings, CancellationToken token)
        {
            _skip = skip;
            return Task.FromResult(true);
        }
        public Task ReportAsync(int completedFiles, int totalFiles)
        {
            Reports.Add((completedFiles, totalFiles));
            if (skipAfterFirst && completedFiles == 1) _skip?.Invoke();
            return Task.CompletedTask;
        }
        public Task StopAsync()
        {
            Stopped = true;
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public async Task RecordingArchiveSwitchKeepsOldRootWhenADestinationFileDiffers()
    {
        using var directory = new SettingsDirectory();
        var paths = new WawiCallPro.Utilities.Operations.ApplicationPaths(directory.Location);
        var destination = Path.Combine(directory.Path, "new-archive");
        Directory.CreateDirectory(paths.RecordingsDirectory);
        Directory.CreateDirectory(destination);
        await File.WriteAllTextAsync(Path.Combine(paths.RecordingsDirectory, "aufnahme.wav"), "source");
        await File.WriteAllTextAsync(Path.Combine(destination, "aufnahme.wav"), "target");
        var snapshot = await directory.Store.LoadAsync();
        await directory.Store.SaveAsync(snapshot.Options with { RecordingStorage = new() { PendingDirectory = destination } }, snapshot);

        using var archive = NewArchive(paths, directory.Store);
        var configuration = new ApplicationConfigurationService(directory.Store, new(paths), archive);
        await configuration.StartAsync(CancellationToken.None);
        Assert.AreEqual(paths.DefaultRecordingsDirectory, paths.RecordingsDirectory);
        Assert.AreEqual(destination, configuration.Current.Options.RecordingStorage.PendingDirectory);
        Assert.AreEqual("source", await File.ReadAllTextAsync(paths.ResolveRecordingPath("aufnahme.wav")));
        Assert.AreEqual("target", await File.ReadAllTextAsync(Path.Combine(destination, "aufnahme.wav")));
        await configuration.StopAsync(CancellationToken.None);
    }

    [TestMethod]
    public void RecordingPatternUsesStableIdsAndRejectsPathSyntax()
    {
        var id = Guid.Parse("a31f0e03-3d61-4e74-8288-0abf04700102");
        var date = new DateTimeOffset(2026, 11, 25, 10, 44, 16, TimeSpan.Zero);
        var stem = RecordingFileName.Format("{Datum}_{Uhrzeit}_{Rufnummer}", date, Interfaces.Telephony.CallDirection.Incoming, id,
            new(Interfaces.Telephony.NumberPresentation.Available, "030 123-456"));
        Assert.AreEqual("2026-11-25_10-44-16_030123456", stem);
        Assert.AreEqual("{Mandant}_{Datum}_{Timestamp}", new RecordingStorageSettings().FileNamePattern);
        Assert.AreEqual("Beispiel_Nord_2026-11-25_10-44-16-000",
            RecordingFileName.Format(RecordingFileName.DefaultPattern, date, null, id, null, "Beispiel/Nord"));
        Assert.AreEqual("OhneMandant_2026-11-25_10-44-16-000",
            RecordingFileName.Format(RecordingFileName.DefaultPattern, date, null, id));
        Assert.AreEqual(id.ToString("N"), RecordingFileName.Format(RecordingFileName.IdPattern, date, null, id));
        Assert.ThrowsExactly<FormatException>(() => RecordingFileName.Format("../{AufnahmeId}", date, null, id));
        Assert.ThrowsExactly<FormatException>(() => RecordingFileName.Format("{NichtVorhanden}", date, null, id));
    }

    [TestMethod]
    public async Task RecordingPatternReadsOldDefaultAsNewDefaultAndKeepsCustomPatterns()
    {
        using var directory = new SettingsDirectory();
        const string json = """{"formatVersion":21,"settings":{"recordingStorage":{"fileNamePattern":"{AufnahmeId}"}}}""";
        await File.WriteAllTextAsync(directory.Location.FilePath, json);
        var legacy = await directory.Store.LoadAsync();
        Assert.AreEqual(RecordingFileName.DefaultPattern, legacy.Options.RecordingStorage.FileNamePattern);
        Assert.AreEqual(json, await File.ReadAllTextAsync(directory.Location.FilePath));
        const string customPattern = "{Rufnummer}_{Datum}";
        await directory.Store.SaveAsync(legacy.Options with { RecordingStorage = new() { FileNamePattern = customPattern } }, legacy);
        Assert.AreEqual(customPattern, (await directory.Store.LoadAsync()).Options.RecordingStorage.FileNamePattern);
    }

    private static WawiCallPro.Utilities.Operations.RecordingArchive NewArchive(WawiCallPro.Utilities.Operations.ApplicationPaths paths, ConfigurationStore store) =>
        new(paths, store, Microsoft.Extensions.Logging.Abstractions.NullLogger<WawiCallPro.Utilities.Operations.RecordingArchive>.Instance);

    [TestMethod]
    public async Task VersionSixDefaultsToDisabledGlobalHotkeysAndVersionSevenPreservesOtherSettings()
    {
        using var directory = new SettingsDirectory();
        const string json = "{\"formatVersion\":6,\"settings\":{\"user\":{\"startMinimized\":true,\"useDirectXRendering\":false}}}";
        await File.WriteAllTextAsync(directory.Location.FilePath, json);
        var old = await directory.Store.LoadAsync();
        Assert.IsTrue(old.RequiresUpgrade); Assert.IsNull(old.Options.User.ShowWindowHotkey); Assert.IsNull(old.Options.User.DialHotkey);
        Assert.AreEqual(json, await File.ReadAllTextAsync(directory.Location.FilePath));
        await directory.Store.SaveAsync(old.Options with { User = old.Options.User with { ShowWindowHotkey = "Ctrl+Alt+F1", DialHotkey = "Ctrl+Alt+F11" } }, old);
        var saved = await directory.Store.LoadAsync();
        Assert.AreEqual(ConfigurationFormat.CurrentVersion, saved.FormatVersion); Assert.AreEqual("Ctrl+Alt+F1", saved.Options.User.ShowWindowHotkey);
        Assert.AreEqual("Ctrl+Alt+F11", saved.Options.User.DialHotkey);
        Assert.IsTrue(saved.Options.User.StartMinimized);
        var bytes = await File.ReadAllBytesAsync(directory.Location.FilePath);
        foreach (var invalid in new[] { "", "Ctrl+Alt+F0", "Ctrl+Alt+F12", "Win+F1", "Ctrl+Alt+F1 ", "Alt+Ctrl+F1", "Ctrl+Ctrl+F1" })
            await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.SaveAsync(saved.Options with { User = saved.Options.User with { DialHotkey = invalid } }, saved));
        await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.SaveAsync(saved.Options with { User = saved.Options.User with { DialHotkey = "Ctrl+Alt+F1" } }, saved));
        CollectionAssert.AreEqual(bytes, await File.ReadAllBytesAsync(directory.Location.FilePath));
        await directory.Store.SaveAsync(saved.Options with { User = saved.Options.User with
        {
            ShowWindowHotkey = "Ctrl+Shift+F11", DialHotkey = "F2",
            CallerLookupHotkey = "Ctrl+Shift+F2", HistoryHotkey = "Ctrl+Shift+F3"
        } }, saved);
        var updated = await directory.Store.LoadAsync();
        Assert.AreEqual("Ctrl+Shift+F11", updated.Options.User.ShowWindowHotkey);
        Assert.AreEqual("F2", updated.Options.User.DialHotkey);
        Assert.AreEqual("Ctrl+Shift+F2", updated.Options.User.CallerLookupHotkey);
        Assert.AreEqual("Ctrl+Shift+F3", updated.Options.User.HistoryHotkey);
        await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.SaveAsync(
            updated.Options with { User = updated.Options.User with { HistoryHotkey = "F2" } }, updated));
        await directory.Store.SaveAsync(updated.Options with { User = updated.Options.User with { ShowWindowHotkey = null, DialHotkey = null } }, updated);
        Assert.IsNull((await directory.Store.LoadAsync()).Options.User.DialHotkey);
    }

    [TestMethod]
    public async Task LegacyDirectXProfileValueIsAcceptedAndOmittedOnSave()
    {
        using var directory = new SettingsDirectory();
        const string json = "{\"formatVersion\":16,\"settings\":{\"user\":{\"startMinimized\":true,\"useDirectXRendering\":false}}}";
        await File.WriteAllTextAsync(directory.Location.FilePath, json);
        var previous = await directory.Store.LoadAsync();
        Assert.IsTrue(previous.Options.User.StartMinimized);
        Assert.AreEqual(json, await File.ReadAllTextAsync(directory.Location.FilePath));
        await directory.Store.SaveAsync(previous.Options, previous);
        Assert.DoesNotContain("useDirectXRendering", await File.ReadAllTextAsync(directory.Location.FilePath));
    }
    [TestMethod]
    public async Task AppUiDirectXUsesTrueDefaultAndHonorsAnExplicitBoolean()
    {
        using var directory = new SettingsDirectory();
        var product = new ProductAppSettings(directory.Location.FilePath);
        Assert.IsTrue(product.ReadDirectXRendering());
        await File.WriteAllTextAsync(product.FilePath, """{"AppUi":{}}""");
        Assert.IsTrue(product.ReadDirectXRendering());
        await File.WriteAllTextAsync(product.FilePath, """{"AppUi":{"UseDirectXRendering":false}}""");
        Assert.IsFalse(product.ReadDirectXRendering());
        await File.WriteAllTextAsync(product.FilePath, """{"AppUi":{"UseDirectXRendering":"false"}}""");
        Assert.ThrowsExactly<ConfigurationException>(() => product.ReadDirectXRendering());
    }

    [TestMethod]
    public async Task VersionOneNumberContextsDoNotAutomaticallyEnablePhoneCacheSources()
    {
        RequireWindows();
        using var directory = new SettingsDirectory();
        const string json = "{\"formatVersion\":1,\"settings\":{\"companies\":[{\"company\":{\"productLine\":\"Pro\",\"installationId\":\"fixture\",\"externalId\":\"01\"},\"defaultPhoneRegion\":\"DE\"}]}}";
        await File.WriteAllTextAsync(directory.Location.FilePath, json);
        var snapshot = await directory.Store.LoadAsync();
        Assert.AreEqual(1, snapshot.FormatVersion);
        Assert.IsTrue(snapshot.RequiresUpgrade);
        Assert.IsFalse(snapshot.Options.Companies.Single().IncludeInPhoneCache);
        Assert.AreEqual(json, await File.ReadAllTextAsync(directory.Location.FilePath));
    }
    private static CompanyKey Company(string installation = "installation-A", LexwareProductLine product = LexwareProductLine.Pro) =>
        new(product, installation, "0007");

    [TestMethod]
    public async Task LegacyBomFileIsUpgradedOnlyOnExplicitSaveWithoutChangingCiphertext()
    {
        RequireWindows();
        using var directory = new SettingsDirectory();
        var password = directory.Protector.Protect("synthetic-migration-password", SipAccountOptions.PasswordPurpose);
        var legacyJson = JsonSerializer.Serialize(new
        {
            sipAccount = new { server = "migration.invalid", username = "synthetic-user", password }
        });
        var originalBytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(legacyJson)).ToArray();
        await File.WriteAllBytesAsync(directory.Location.FilePath, originalBytes);
        var legacy = await directory.Store.LoadAsync();

        Assert.AreEqual(0, legacy.FormatVersion);
        Assert.IsTrue(legacy.RequiresUpgrade);
        Assert.IsTrue(legacy.IsSipConfigured);
        Assert.IsTrue(legacy.Options.User.ShowCallNotifications);
        Assert.AreEqual(100, legacy.Options.Devices.PlaybackVolumePercent);
        Assert.AreEqual(CommunicationDatabaseProvider.Sqlite, legacy.Options.Database.Provider);
        CollectionAssert.AreEqual(originalBytes, await File.ReadAllBytesAsync(directory.Location.FilePath));
        Assert.IsFalse(File.Exists(directory.Location.FilePath + ".lock"));

        await directory.Store.SaveAsync(legacy.Options, legacy);
        var current = await directory.Store.LoadAsync();
        Assert.AreEqual(ConfigurationFormat.CurrentVersion, current.FormatVersion);
        Assert.IsFalse(current.RequiresUpgrade);
        var savedJson = await File.ReadAllTextAsync(directory.Location.FilePath);
        Assert.Contains("\"formatVersion\": " + ConfigurationFormat.CurrentVersion, savedJson);
        Assert.DoesNotContain("synthetic-migration-password", savedJson);
        Assert.AreEqual(JsonSerializer.Serialize(password), JsonSerializer.Serialize(current.Options.SipAccount!.Password));
    }

    [TestMethod]
    public async Task ScopedEditRoundTripsAllOtherSettingsAndProtectedDatabaseCredentials()
    {
        RequireWindows();
        using var directory = new SettingsDirectory();
        var key = Company();
        const string connection = "Server=synthetic.invalid;Database=communications;User Id=test;Password=synthetic-db-password";
        var options = new ApplicationOptions
        {
            User = new UserSettings { PreferredCompany = key },
            Devices = new AudioDeviceSettings { CaptureDeviceId = "capture-ä-001", RingDeviceId = "ring-002", RingVolumePercent = 70, WindowsRingtoneFile = "Windows Ringin.wav" },
            Database = new CommunicationDatabaseSettings
            {
                Provider = CommunicationDatabaseProvider.SqlServer,
                ConnectionString = directory.Protector.Protect(connection, CommunicationDatabaseSettings.ConnectionStringPurpose)
            },
            Companies = [new CompanySettings { Company = key, DefaultPhoneRegion = "DE", LocalAreaCode = "030" }]
        };
        await directory.Store.SaveAsync(options);
        var first = await directory.Store.LoadAsync();
        await directory.Store.SaveAsync(first.Options with { User = first.Options.User with { StartMinimized = true } }, first);
        var second = await directory.Store.LoadAsync();

        Assert.IsFalse(first.Options.User.StartMinimized);
        Assert.IsTrue(second.Options.User.StartMinimized);
        Assert.AreEqual(key, second.Options.User.PreferredCompany);
        Assert.AreEqual("capture-ä-001", second.Options.Devices.CaptureDeviceId);
        Assert.AreEqual(70, second.Options.Devices.RingVolumePercent);
        Assert.AreEqual("Windows Ringin.wav", second.Options.Devices.WindowsRingtoneFile);
        Assert.AreEqual("030", second.Options.FindCompanySettings(key)!.LocalAreaCode);
        Assert.AreEqual(CommunicationDatabaseProvider.SqlServer, second.Options.Database.Provider);
        using var revealed = directory.Protector.Unprotect(second.Options.Database.ConnectionString!, CommunicationDatabaseSettings.ConnectionStringPurpose);
        Assert.AreEqual(connection, revealed.Reveal());
        var saved = await File.ReadAllTextAsync(directory.Location.FilePath);
        Assert.DoesNotContain(connection, saved);
        Assert.DoesNotContain("synthetic-db-password", saved);
        Assert.DoesNotContain("synthetic.invalid", saved);
    }

    [TestMethod]
    public async Task VersionSeventeenKeepsTheBuiltInRingtoneAndPathsAreRejected()
    {
        using var directory = new SettingsDirectory();
        await File.WriteAllTextAsync(directory.Location.FilePath, """{"formatVersion":17,"settings":{"devices":{"ringVolumePercent":30}}}""");
        var before = await directory.Store.LoadAsync();
        Assert.IsNull(before.Options.Devices.WindowsRingtoneFile);
        Assert.AreEqual(30, before.Options.Devices.RingVolumePercent);
        foreach (var path in new[] { "../Ring01.wav", @"Media\Ring01.wav", @"C:\Windows\Media\Ring01.wav", "Ring01.mp3" })
        {
            var edited = before.Options with { Devices = before.Options.Devices with { WindowsRingtoneFile = path } };
            await Assert.ThrowsAsync<ConfigurationException>(() => directory.Store.SaveAsync(edited, before));
        }
        Assert.AreEqual(17, (await directory.Store.LoadAsync()).FormatVersion);
    }

    [TestMethod]
    public async Task FutureVersionsAndUnversionedNewFieldsRemainUntouched()
    {
        using var directory = new SettingsDirectory();
        string[] invalid =
        [
            "{\"formatVersion\":" + (ConfigurationFormat.CurrentVersion + 1) + ",\"settings\":{}}",
            "{\"formatVersion\":0,\"settings\":{}}",
            "{\"formatVersion\":-1,\"settings\":{}}",
            "{\"formatVersion\":\"synthetic-value\",\"settings\":{}}",
            "{\"formatVersion\":1}",
            "{\"formatVersion\":1,\"settings\":null}",
            "{\"formatVersion\":1,\"settings\":{},\"unexpected\":\"synthetic-value\"}",
            "{\"formatVersion\":1,\"settings\":{\"unexpected\":\"synthetic-value\"}}",
            "{\"user\":{}}",
            "{\"formatVersion\":1,\"formatVersion\":1,\"settings\":{}}"
        ];
        foreach (var json in invalid)
        {
            await File.WriteAllTextAsync(directory.Location.FilePath, json);
            var failure = await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.LoadAsync());
            Assert.DoesNotContain("synthetic-value", failure.ToString());
            Assert.AreEqual(json, await File.ReadAllTextAsync(directory.Location.FilePath));
        }
    }

    [TestMethod]
    public async Task CompanyOverridesUseFullSourceIdentityAndKeepLeadingZeros()
    {
        using var directory = new SettingsDirectory();
        var first = Company();
        var otherInstallation = Company("installation-B");
        var otherProduct = Company(product: LexwareProductLine.FinOffice);
        var options = new ApplicationOptions
        {
            Companies =
            [
                new CompanySettings { Company = first, DefaultPhoneRegion = "DE", LocalAreaCode = "030" },
                new CompanySettings { Company = otherInstallation, DefaultPhoneRegion = "AT", LocalAreaCode = "01" },
                new CompanySettings { Company = otherProduct, DefaultPhoneRegion = "CH", LocalAreaCode = "044" }
            ]
        };
        await directory.Store.SaveAsync(options);
        var loaded = (await directory.Store.LoadAsync()).Options;
        Assert.AreEqual("030", loaded.FindCompanySettings(first)!.LocalAreaCode);
        Assert.AreEqual("AT", loaded.FindCompanySettings(otherInstallation)!.DefaultPhoneRegion);
        Assert.AreEqual("CH", loaded.FindCompanySettings(otherProduct)!.DefaultPhoneRegion);
        Assert.IsNull(loaded.FindCompanySettings(new CompanyKey(LexwareProductLine.Pro, "installation-A", "7")));
        Assert.IsNull(loaded.User.PreferredCompany);
    }

    [TestMethod]
    public void InvalidDeviceCompanyAndDatabaseScopesFailEvenWithoutSipAccount()
    {
        using var directory = new SettingsDirectory();
        var key = Company();
        ApplicationOptions[] invalid =
        [
            new() { User = null! },
            new() { Devices = null! },
            new() { Devices = new() { CaptureDeviceId = "synthetic-value\r\n" } },
            new() { Devices = new() { PlaybackVolumePercent = 101, RingVolumePercent = -1 } },
            new() { Database = null! },
            new() { Database = new() { Provider = (CommunicationDatabaseProvider)999 } },
            new() { Database = new() { SqliteFileName = "../synthetic-value.db" } },
            new() { Database = new() { SqliteFileName = "NUL.db" } },
            new() { Companies = default },
            new() { Companies = [null!] },
            new() { Companies = [new CompanySettings { Company = null! }] },
            new() { Companies = [new CompanySettings { Company = key }, new CompanySettings { Company = key }] },
            new() { Companies = [new CompanySettings { Company = key, DefaultPhoneRegion = "de" }] },
            new() { Companies = [new CompanySettings { Company = key, LocalAreaCode = "synthetic-value" }] }
        ];
        foreach (var options in invalid)
        {
            var failure = Assert.ThrowsExactly<ConfigurationException>(() => directory.Validator.Validate(options));
            Assert.DoesNotContain("synthetic-value", failure.ToString());
        }
    }

    [TestMethod]
    public async Task DatabaseCredentialRulesDoNotPermitPlaintextOrSipPurpose()
    {
        RequireWindows();
        using var directory = new SettingsDirectory();
        var wrongPurpose = directory.Protector.Protect("synthetic-database-password", SipAccountOptions.PasswordPurpose);
        foreach (var provider in new[] { CommunicationDatabaseProvider.SqlServer, CommunicationDatabaseProvider.MySql, CommunicationDatabaseProvider.PostgreSql })
        {
            var options = new ApplicationOptions { Database = new() { Provider = provider, ConnectionString = wrongPurpose } };
            var failure = Assert.ThrowsExactly<ConfigurationException>(() => directory.Validator.Validate(options));
            Assert.AreEqual("database.connectionString", failure.Issues.Single().Field);
        }
        var sqlite = new ApplicationOptions { Database = new() { ConnectionString = wrongPurpose } };
        Assert.ThrowsExactly<ConfigurationException>(() => directory.Validator.Validate(sqlite));
        var json = "{\"formatVersion\":1,\"settings\":{\"database\":{\"provider\":\"SqlServer\",\"connectionString\":\"synthetic-database-password\"}}}";
        await File.WriteAllTextAsync(directory.Location.FilePath, json);
        var parseFailure = await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.LoadAsync());
        Assert.DoesNotContain("synthetic-database-password", parseFailure.ToString());
    }

    [TestMethod]
    public async Task StaleWriterCannotDropAnAlreadySavedUserPreference()
    {
        using var directory = new SettingsDirectory();
        await directory.Store.SaveAsync(new ApplicationOptions());
        var firstEditor = await directory.Store.LoadAsync();
        var secondEditor = await directory.Store.LoadAsync();
        await directory.Store.SaveAsync(secondEditor.Options with { User = new UserSettings { StartMinimized = true } }, secondEditor);
        var latestBytes = await File.ReadAllBytesAsync(directory.Location.FilePath);

        await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.SaveAsync(
            firstEditor.Options with { Devices = new AudioDeviceSettings { MicrophoneMuted = true } }, firstEditor));

        CollectionAssert.AreEqual(latestBytes, await File.ReadAllBytesAsync(directory.Location.FilePath));
        var loaded = await directory.Store.LoadAsync();
        Assert.IsTrue(loaded.Options.User.StartMinimized);
        Assert.IsFalse(loaded.Options.Devices.MicrophoneMuted);
    }

    [TestMethod]
    public async Task MissingAndForeignSnapshotsCannotOverwriteAnotherFile()
    {
        using var directory = new SettingsDirectory();
        using var otherDirectory = new SettingsDirectory();
        var missing = await directory.Store.LoadAsync();
        await directory.Store.SaveAsync(new ApplicationOptions());
        await otherDirectory.Store.SaveAsync(new ApplicationOptions());
        var foreign = await otherDirectory.Store.LoadAsync();
        await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.SaveAsync(new ApplicationOptions(), missing));
        await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.SaveAsync(new ApplicationOptions()));
        Assert.ThrowsExactly<ConfigurationException>(() => directory.Store.SaveAsync(new ApplicationOptions(), foreign));
    }

    [TestMethod]
    public async Task ConcurrentStoresAcceptAtMostOneEditFromTheSameSnapshot()
    {
        using var directory = new SettingsDirectory();
        await directory.Store.SaveAsync(new ApplicationOptions());
        var snapshot = await directory.Store.LoadAsync();
        var secondStore = new ConfigurationStore(directory.Location, directory.Validator, null);
        async Task<bool> Save(ConfigurationStore store, ApplicationOptions options)
        {
            try { await store.SaveAsync(options, snapshot); return true; }
            catch (ConfigurationException) { return false; }
        }
        var results = await Task.WhenAll(
            Task.Run(() => Save(directory.Store, snapshot.Options with { User = new UserSettings { StartMinimized = true } })),
            Task.Run(() => Save(secondStore, snapshot.Options with { Devices = new AudioDeviceSettings { MicrophoneMuted = true } })));
        Assert.AreEqual(1, results.Count(result => result));
        var latest = await directory.Store.LoadAsync();
        Assert.IsTrue(latest.Options.User.StartMinimized ^ latest.Options.Devices.MicrophoneMuted);
        Assert.IsEmpty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [TestMethod]
    public async Task HeldWriteLockFailsWithoutChangingTheFile()
    {
        using var directory = new SettingsDirectory();
        await directory.Store.SaveAsync(new ApplicationOptions());
        var snapshot = await directory.Store.LoadAsync();
        var before = await File.ReadAllBytesAsync(directory.Location.FilePath);
        using (var writeLock = new FileStream(directory.Location.FilePath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsExactlyAsync<ConfigurationException>(() => directory.Store.SaveAsync(snapshot.Options, snapshot));
        }
        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(directory.Location.FilePath));
    }

    [TestMethod]
    public async Task HostReportsFormatStatusWithoutRestoringPreferencesOrExposingCompanySettings()
    {
        using var directory = new SettingsDirectory();
        foreach (var legacy in new[] { true, false })
        {
            var json = legacy ? "{}" : "{\"formatVersion\":1,\"settings\":{\"user\":{\"preferredCompany\":{\"productLine\":\"Pro\",\"installationId\":\"synthetic-tenant-marker\",\"externalId\":\"0007\"}}}}";
            await File.WriteAllTextAsync(directory.Location.FilePath, json);
            var host = WawiCallHost.CreateBuilder(Assembly.GetExecutingAssembly()).ConfigureServices(services =>
            {
                services.AddSingleton(directory.Location);
                services.AddSingleton<IUiDispatcher, InlineUiDispatcher>();
            }).Build();
            await HostExecution.RunAsync(host, async token =>
            {
                var diagnostic = await host.Services.GetRequiredService<HostDiagnostics>().CaptureAsync(token);
                Assert.AreEqual(legacy ? 0 : 1, diagnostic.SettingsFormatVersion);
                Assert.IsTrue(diagnostic.SettingsUpgradeRequired);
                Assert.IsFalse(diagnostic.CompanySelected);
                Assert.DoesNotContain("synthetic-tenant-marker", JsonSerializer.Serialize(diagnostic));
            });
        }
    }

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("This integration test requires Windows DPAPI.");
    }

    private sealed class SettingsDirectory : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WawiCallPro.SettingsTests-" + Guid.NewGuid().ToString("N"));
        internal WindowsUserSecretProtector Protector { get; } = new();
        internal ConfigurationLocation Location { get; }
        internal ApplicationOptionsValidator Validator { get; }
        internal ConfigurationStore Store { get; }

        internal SettingsDirectory()
        {
            Location = new ConfigurationLocation(Path);
            Validator = new ApplicationOptionsValidator(Protector);
            Store = new ConfigurationStore(Location, Validator, null);
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            var resolved = System.IO.Path.GetFullPath(Path);
            var temporaryRoot = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());
            if (!resolved.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase) ||
                !System.IO.Path.GetFileName(resolved).StartsWith("WawiCallPro.SettingsTests-", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected test cleanup path.");
            Directory.Delete(resolved, true);
        }
    }
}
