using System.Diagnostics;
using System.Reflection;
using CSCore.Codecs.WAV;
using CSCore.CoreAudioAPI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WawiCallPro.Audio;
using WawiCallPro.Core.Threading;
using WawiCallPro.Database;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Persistence;
using WawiCallPro.Utilities.Security;

namespace WawiCallPro.G1Audio;

internal static class Program
{
    private static readonly CompanyKey TestCompany = new(LexwareProductLine.Pro, "g1-local-test", "audio");
    private static readonly Assembly Entry = typeof(Program).Assembly;

    private static async Task<int> Main(string[] args)
    {
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        try
        {
            if (args is ["--self-test"]) return AudioEvidence.SelfTest();
            if (ApplicationDescriptor.FromAssembly(Entry).ProductLine != "Pro")
                throw new TestRunException("Das G1-Prüfprogramm benötigt einen Pro-Debug-Build.");
            if (args is ["--check"])
            {
                var options = await ReadProSettingsAsync(cancel.Token);
                var devices = ResolveDevices(options.Devices);
                Console.WriteLine($"SIP-Profil vorhanden. Aufnahme: {devices.CaptureDeviceName}. Ausgabe: {devices.PlaybackDeviceName}.");
                return 0;
            }
            var playoutDelay = ParsePlayoutDelay(ref args);
            if (args is ["--check-storage"]) return await RunAsync(null, null, null, playoutDelay, cancel.Token);
            if (args is ["--dial", var number] && ValidNumber(number))
                return await RunAsync(number, null, null, playoutDelay, cancel.Token);
            if (args is ["--dial", var singleCodecNumber, "--codec", "PCMA" or "PCMU" or "G722"] && ValidNumber(singleCodecNumber))
                return await RunAsync(singleCodecNumber, args[3], null, playoutDelay, cancel.Token);
            if (args is ["--dial", var headsetNumber, "--codec", "PCMA" or "PCMU" or "G722", "--headset", var headset]
                && ValidNumber(headsetNumber) && !string.IsNullOrWhiteSpace(headset))
                return await RunAsync(headsetNumber, args[3], headset, playoutDelay, cancel.Token);
            if (args is ["--listen", var directory])
            {
                await ListenAsync(Path.GetFullPath(directory), null, cancel.Token);
                return 0;
            }
            if (args is ["--listen", var headsetDirectory, "--headset", var listenHeadset] && !string.IsNullOrWhiteSpace(listenHeadset))
            {
                await ListenAsync(Path.GetFullPath(headsetDirectory), listenHeadset, cancel.Token);
                return 0;
            }
            Console.WriteLine("G1Audio.TestWorker --check | --check-storage | --dial <Testnummer> [--codec PCMA|PCMU|G722 [--headset <Gerätename>]] [--rtp-start-ms 60|40] | --listen <Laufordner> [--headset <Gerätename>] | --self-test");
            return args.Length == 0 ? 0 : 2;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Console.WriteLine("Prüfung abgebrochen.");
            return 130;
        }
        catch (TestRunException error) { Console.Error.WriteLine(error.Message); }
        catch (TelephonyException error) { Console.Error.WriteLine(error.Message); }
        catch (Exception error) { Console.Error.WriteLine($"G1 abgebrochen ({error.GetType().Name})."); }
        return 1;
    }

    private static int ParsePlayoutDelay(ref string[] args)
    {
        if (args.Length < 4 || args[0] != "--dial" || args[^2] != "--rtp-start-ms") return 60;
        var milliseconds = args[^1] switch
        {
            "60" => 60,
            "40" => 40,
            _ => throw new TestRunException("Für den G1-Vergleich sind 40 oder 60 ms RTP-Startpuffer vorgesehen.")
        };
        args = args[..^2];
        return milliseconds;
    }

    private static bool ValidNumber(string number) => number.Length <= 24 && number.Any(char.IsAsciiDigit)
        && number.All(c => char.IsAsciiDigit(c) || c is '+' or '*' or '#' or ' ');

    private static SipAccountOptions? SelectCodec(SipAccountOptions? account, string? codec)
    {
        if (account is null || codec is null) return account;
        return new()
        {
            Server = account.Server, Port = account.Port, Transport = account.Transport,
            Username = account.Username, AuthenticationUsername = account.AuthenticationUsername, Password = account.Password,
            Connection = account.Connection with { CodecOrder = codec }
        };
    }

    private static async Task<ApplicationOptions> ReadProSettingsAsync(CancellationToken token)
    {
        var options = await LoadProSettingsAsync(token);
        if (options.SipAccount is null)
            throw new TestRunException("Im lokalen Pro-Profil fehlt das SIP-Konto.");
        return options;
    }

    private static async Task<ApplicationOptions> LoadProSettingsAsync(CancellationToken token)
    {
        var pro = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WawiCallPro", "Pro");
        var store = CreateStore(new(pro));
        return (await store.LoadAsync(token)).Options;
    }

    private static ConfigurationStore CreateStore(ConfigurationLocation location) =>
        new(location, new ApplicationOptionsValidator(new WindowsUserSecretProtector()));

    private static AudioDeviceSettings ResolveDevices(AudioDeviceSettings saved)
        => ResolveDevices(saved, null);

    private static AudioDeviceSettings ResolveDevices(AudioDeviceSettings saved, string? headsetName)
    {
        using var devices = new MMDeviceEnumerator();
        using var microphone = headsetName is null ? Resolve(devices, DataFlow.Capture, saved.CaptureDeviceId)
            : ResolveByName(devices, DataFlow.Capture, headsetName);
        using var headset = headsetName is null ? Resolve(devices, DataFlow.Render, saved.PlaybackDeviceId)
            : ResolveByName(devices, DataFlow.Render, headsetName);
        using var microphoneVolume = AudioEndpointVolume.FromDevice(microphone);
        if (saved.MicrophoneMuted || microphoneVolume.IsMuted)
            throw new TestRunException("Das in Pro gewählte Mikrofon ist stumm. Bitte vor der Prüfung lokal prüfen.");
        return new AudioDeviceSettings
        {
            CaptureDeviceId = microphone.DeviceID,
            CaptureDeviceName = microphone.FriendlyName,
            PlaybackDeviceId = headset.DeviceID,
            PlaybackDeviceName = headset.FriendlyName,
            CaptureBufferMilliseconds = saved.CaptureBufferMilliseconds,
            PlaybackBufferMilliseconds = saved.PlaybackBufferMilliseconds,
            MicrophoneVolumePercent = saved.MicrophoneVolumePercent,
            PlaybackVolumePercent = saved.PlaybackVolumePercent,
            RingVolumePercent = 0,
            RecordingReceiveSource = RecordingReceiveSource.Rtp
        };
    }

    private static MMDevice ResolveByName(MMDeviceEnumerator devices, DataFlow flow, string name)
    {
        using var endpoints = devices.EnumAudioEndpoints(flow, DeviceState.Active);
        var matches = new List<string>();
        foreach (var endpoint in endpoints)
        {
            using (endpoint)
                if (endpoint.FriendlyName.Contains(name, StringComparison.OrdinalIgnoreCase)) matches.Add(endpoint.DeviceID);
        }
        if (matches.Count == 1) return devices.GetDevice(matches[0]);
        throw new TestRunException("Das gewählte Headset muss genau einen aktiven Aufnahme- und Ausgabe-Endpunkt haben.");
    }

    private static MMDevice Resolve(MMDeviceEnumerator devices, DataFlow flow, string? id)
    {
        var endpoint = id is null ? devices.GetDefaultAudioEndpoint(flow, Role.Multimedia) : devices.GetDevice(id);
        if (endpoint.DeviceState == DeviceState.Active) return endpoint;
        endpoint.Dispose();
        throw new TestRunException("Ein in Pro gewählter Audio-Endpunkt ist nicht aktiv.");
    }

    private static async Task<int> RunAsync(string? destination, string? codec, string? headsetName, int playoutDelay, CancellationToken token)
    {
        var options = destination is null ? new ApplicationOptions() : await ReadProSettingsAsync(token);
        var devices = destination is null ? options.Devices : ResolveDevices(options.Devices, headsetName);
        var root = Path.Combine(Environment.CurrentDirectory, ".artifacts",
            $"g1-audio-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        var location = new ConfigurationLocation(Path.Combine(root, "profile"));
        var timing = destination is null ? null : new RtpPlayoutEvidence(TimeProvider.System, playoutDelay);
        using var playback = timing is null ? null : new PlaybackEvidence(timing);
        var probe = new AudioEvidence { Playback = playback };
        playback?.Start();
        Directory.CreateDirectory(root);
        Console.WriteLine($"Laufordner {root}");
        if (destination is not null)
            Console.WriteLine($"Aufnahme: {devices.CaptureDeviceName}. Ausgabe: {devices.PlaybackDeviceName}. RTP-Startpuffer: {playoutDelay} ms.");
        if (codec is not null) Console.WriteLine($"Codec-Angebot für diesen Prüflauf: {codec}.");
        try
        {
            await CreateStore(location).SaveAsync(new ApplicationOptions { SipAccount = SelectCodec(options.SipAccount, codec), Devices = devices },
                cancellationToken: token);
            using var host = WawiCallHost.CreateBuilder(Entry).ConfigureServices(services =>
            {
                services.AddSingleton(location);
                services.AddSingleton(probe);
                services.AddSingleton<IUiDispatcher, InlineUiDispatcher>();
                services.AddSingleton<WindowsSipMediaSessionFactory>();
                services.AddSingleton<LivePersistedSipMediaSessionFactory>();
                services.AddSingleton<ISipMediaSessionFactory, MeasuredMediaFactory>();
                if (timing is not null)
                    services.AddSingleton<ISipRtpPcmBridgeFactory>(provider => new SipRtpPcmBridgeFactory(
                        provider.GetRequiredService<IRtpAudioPacketBufferFactory>(), provider.GetRequiredService<TimeProvider>(),
                        provider.GetRequiredService<ILogger<SipRtpPcmBridgeFactory>>())
                    {
                        InitialPlayoutDelay = TimeSpan.FromMilliseconds(playoutDelay),
                        ReceiveDiagnostics = timing
                    });
                services.AddAudioConversion();
                services.AddPersistedRecordings();
                services.AddSipTelephony(false);
            }).Build();
            await host.StartAsync(token);
            try
            {
                var services = host.Services;
                var database = await services.GetRequiredService<ICommunicationDatabase>().CreateAndMigrateAsync(cancellationToken: token);
                if (database.State != DatabaseSchemaState.Current)
                    throw new TestRunException($"Die isolierte SQLite-Datenbank ist nicht bereit ({database.State}).");
                Console.WriteLine($"Isolierte SQLite-Datenbank auf Schemaversion {database.LatestAvailableVersion}.");
                await services.GetRequiredService<ICompanyRepository>().WriteAsync(
                    new(new(TestCompany, "G1 Audiotest"), null, DateTimeOffset.UtcNow), token);
                if (destination is null) return await CheckStorageAsync(services, token);
                return await CallAsync(services, probe, devices, destination, root, token);
            }
            finally { await host.StopAsync(); }
        }
        finally
        {
            // Only the profile created for this invocation contains the temporary copy of the SIP settings.
            try
            {
                timing?.Save(root);
                playback?.Save(root);
            }
            finally { File.Delete(location.FilePath); }
        }
    }

    private static async Task<int> CheckStorageAsync(IServiceProvider services, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var call = new CallSnapshot
        {
            Id = Guid.NewGuid(), Company = TestCompany, Revision = 0, Direction = CallDirection.Outgoing,
            State = CallState.Created, LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Unknown),
            StartedAtUtc = now, StateChangedAtUtc = now
        };
        var saved = await services.GetRequiredService<ISipCallPersistence>().SaveAsync(call, token);
        var id = Guid.NewGuid();
        var journal = await services.GetRequiredService<IRecordingJournal>().BeginAsync(
            new(new(id, saved.Id, "synthetic.wav", "wav", null, RecordingAvailability.Pending), null, now),
            new(new(id, saved.Id, now, null, PcmRecordingState.Capturing, 16000, 1), null, now), token);
        var persisted = await services.GetRequiredService<ICallRepository>().GetAsync(saved.Id, token);
        if (persisted?.History.Call.Company != TestCompany || journal.Capture.Capture.CallId != saved.Id)
            throw new TestRunException("Das Aufnahmejournal gehört nicht zum gespeicherten Testgespräch.");
        Console.WriteLine("Testmandant, Gespräch und Aufnahmejournal wurden gespeichert und geprüft.");
        return 0;
    }

    private static async Task<int> CallAsync(IServiceProvider services, AudioEvidence probe, AudioDeviceSettings devices,
        string destination, string root, CancellationToken token)
    {
        var connection = services.GetRequiredService<ITelephonyConnection>();
        var telephony = services.GetRequiredService<ITelephonyService>();
        var recording = services.GetRequiredService<ILiveCallRecordingService>();
        await connection.ConnectAsync(token);
        try
        {
            await WaitAsync(() => telephony.Registration.State is RegistrationState.Registered or RegistrationState.Failed, 20, token);
            if (telephony.Registration.State != RegistrationState.Registered)
                throw new TestRunException($"SIP-Anmeldung fehlgeschlagen ({telephony.Registration.ErrorCode}).");
            Console.WriteLine("SIP angemeldet. Testanruf wird gewählt.");
            var id = await telephony.DialAsync(TestCompany, destination, token);
            CallSnapshot? Snapshot() => telephony.GetCalls().FirstOrDefault(call => call.Id == id);
            bool Ended() => Snapshot()?.State is CallState.Ended or CallState.Failed;
            try
            {
                await WaitAsync(() => Snapshot()?.State == CallState.Connected || Ended(), 30, token);
                if (Ended()) throw new TestRunException($"Testanruf endete vor der Verbindung ({Snapshot()?.EndReason}).");
                using var mediaWindow = CancellationTokenSource.CreateLinkedTokenSource(token);
                var loopback = new WasapiEvidenceCapture(probe).RunAsync(devices.PlaybackDeviceId!, mediaWindow.Token);
                try
                {
                    Console.WriteLine("Verbunden. Bitte abwechselnd in Telefon und Headset sprechen, bis das Gespräch endet.");
                    try { await recording.StartLiveRecordingAsync(id, token); }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        Console.WriteLine($"Aufnahmestart: {recording.GetRecording(id).Failure} ({error.GetType().Name}).");
                    }
                    try { await WaitAsync(Ended, 20, token); }
                    catch (TimeoutException) { }
                    if (!Ended() && recording.GetRecording(id).State == LiveRecordingState.Recording)
                        await recording.StopLiveRecordingAsync(id, token);
                }
                finally
                {
                    await mediaWindow.CancelAsync();
                    await loopback;
                }
            }
            finally
            {
                try { if (!Ended()) await telephony.HangUpAsync(id); }
                finally
                {
                    Console.WriteLine($"Aufnahmestatus: {recording.GetRecording(id).State}.");
                    probe.Save(root);
                }
            }
            return probe.HasLatency && probe.HasBothSignals && probe.Playback?.HasLatencyBreakdown == true
                && recording.GetRecording(id).State == LiveRecordingState.Completed ? 0 : 3;
        }
        finally { await connection.DisconnectAsync(); }
    }

    private static async Task WaitAsync(Func<bool> condition, int seconds, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed >= TimeSpan.FromSeconds(seconds)) throw new TimeoutException();
            await Task.Delay(50, token);
        }
    }

    private static async Task ListenAsync(string directory, string? headsetName, CancellationToken token)
    {
        var saved = (await LoadProSettingsAsync(token)).Devices;
        using var endpoints = new MMDeviceEnumerator();
        using var output = headsetName is null ? Resolve(endpoints, DataFlow.Render, saved.PlaybackDeviceId)
            : ResolveByName(endpoints, DataFlow.Render, headsetName);
        var devices = saved with { PlaybackDeviceId = output.DeviceID };
        using var services = new ServiceCollection().AddAudioConversion().BuildServiceProvider();
        var playback = services.GetRequiredService<IHistoryRecordingOutput>();
        foreach (var (file, label) in new[] { (AudioEvidence.RemoteWave, "Gegenstelle"), (AudioEvidence.LocalWave, "Headset-Mikrofon") })
        {
            var path = Path.Combine(directory, file);
            if (!File.Exists(path)) throw new TestRunException($"Die WAV-Datei für {label} fehlt.");
            Console.WriteLine($"Hörprobe: {label}.");
            using var wave = new WaveFileReader(path);
            playback.Play(wave, devices, token);
        }
    }

    private sealed class TestRunException(string message) : Exception(message);
}
