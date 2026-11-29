using Azure.Core;
using Microsoft.CognitiveServices.Speech;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Audio;

internal sealed class AzureAnnouncementSpeech(Func<SpeechConfig> createConfig) : CloudAnnouncementSpeech(Voices)
{
    internal ILogger? Logger { get; init; }

    internal AzureAnnouncementSpeech(Uri endpoint, TokenCredential credential)
        : this(() => SpeechConfig.FromEndpoint(endpoint, credential)) { }

    internal static readonly IReadOnlyList<AnnouncementVoice> Voices = Array.AsReadOnly<AnnouncementVoice>(
        [new("de-DE-KatjaNeural", "Katja (Neural)", "de-DE"), new("de-DE-ConradNeural", "Conrad (Neural)", "de-DE")]);

    protected override async Task<IEnumerable<AnnouncementVoice>> QueryVoicesAsync(CancellationToken token)
    {
        using var synthesizer = new SpeechSynthesizer(createConfig(), audioConfig: null);
        using var result = await synthesizer.GetVoicesAsync(GermanLocale).WaitAsync(token).ConfigureAwait(false);
        if (result.Reason != ResultReason.VoicesListRetrieved)
            throw new AnnouncementSpeechException("Azure Speech konnte die Stimmenliste nicht abrufen.");
        return result.Voices.Where(voice => voice.Locale == GermanLocale && voice.VoiceType == SynthesisVoiceType.OnlineNeural
            && voice.ShortName.EndsWith("Neural", StringComparison.Ordinal))
            .Select(voice => new AnnouncementVoice(voice.ShortName, voice.LocalName, voice.Locale)).ToArray();
    }

    protected override async Task<byte[]> SynthesizeAsync(string text, AnnouncementVoice voice, CancellationToken token)
    {
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            throw new AnnouncementSpeechException("Azure Speech benötigt unter Windows einen x64- oder ARM64-Prozess.");

        try
        {
            var config = createConfig();
            config.SpeechSynthesisVoiceName = voice.Id;
            config.SetSpeechSynthesisOutputFormat(SpeechSynthesisOutputFormat.Riff16Khz16BitMonoPcm);
            using var synthesizer = new SpeechSynthesizer(config, audioConfig: null);
            token.ThrowIfCancellationRequested();
            var pending = synthesizer.SpeakTextAsync(text);
            try
            {
                using var result = await pending.WaitAsync(token).ConfigureAwait(false);
                if (result.Reason == ResultReason.SynthesizingAudioCompleted) return result.AudioData;
                var error = SpeechSynthesisCancellationDetails.FromResult(result).ErrorCode;
                throw new AnnouncementSpeechException(error switch
                {
                    CancellationErrorCode.AuthenticationFailure or CancellationErrorCode.Forbidden =>
                        "Azure Speech hat den Zugang abgelehnt. Anmeldung und Berechtigung prüfen.",
                    CancellationErrorCode.TooManyRequests => "Azure Speech meldet ein Kontingent- oder Nutzungslimit.",
                    _ => "Azure Speech konnte die Ansage nicht erzeugen."
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                await FinishCancelledSynthesisAsync(synthesizer.StopSpeakingAsync, async () =>
                {
                    using var abandoned = await pending.ConfigureAwait(false);
                }, Logger).ConfigureAwait(false);
                throw;
            }
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or AnnouncementSpeechException))
        {
            token.ThrowIfCancellationRequested();
            throw new AnnouncementSpeechException("Azure Speech konnte die Ansage nicht erzeugen. Anmeldung und Verbindung prüfen.");
        }
    }

    internal static async Task FinishCancelledSynthesisAsync(Func<Task> stop, Func<Task> observe, ILogger? logger)
    {
        var failed = false;
        try { await stop().ConfigureAwait(false); }
        catch (Exception) { failed = true; }
        try { await observe().ConfigureAwait(false); }
        catch (Exception) { failed = true; }
        if (failed && logger is not null) OperationEvents.Write(logger, OperationEvent.AzureSpeechCancellationCleanupFailed);
    }
}
