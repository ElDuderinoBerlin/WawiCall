using CSCore.CoreAudioAPI;

namespace WawiCallPro.Audio;

internal static class RingtoneEndpointPlayback
{
    private static readonly TimeSpan EndpointCheckInterval = TimeSpan.FromMilliseconds(200);
    private const int DeviceInvalidated = unchecked((int)0x88890004);
    private const int DeviceNotFound = unchecked((int)0x80070490);

    internal static async Task RunAsync(Func<string?> resolve, Func<string, CancellationToken, Task> play, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var endpoint = resolve();
            if (endpoint is null)
            {
                await Task.Delay(EndpointCheckInterval, token).ConfigureAwait(false);
                continue;
            }

            using var segment = CancellationTokenSource.CreateLinkedTokenSource(token);
            var switching = false;
            try
            {
                var playback = play(endpoint, segment.Token);
                try
                {
                    using var checks = new PeriodicTimer(EndpointCheckInterval);
                    while (!playback.IsCompleted)
                    {
                        var nextCheck = checks.WaitForNextTickAsync(segment.Token).AsTask();
                        if (await Task.WhenAny(playback, nextCheck).ConfigureAwait(false) == playback) break;
                        if (!await nextCheck.ConfigureAwait(false)) break;
                        switching = !SameEndpoint(endpoint, resolve());
                        if (switching) break;
                    }
                }
                finally
                {
                    // Finish releasing the old player before opening the same source on a new endpoint.
                    await segment.CancelAsync().ConfigureAwait(false);
                    await playback.ConfigureAwait(false);
                }
                if (!switching && SameEndpoint(endpoint, resolve())) return;
            }
            catch (OperationCanceledException) when (switching && !token.IsCancellationRequested)
            {
                // The desired endpoint changed while the source was still playing.
            }
            catch (Exception error) when (error is WasapiHistoryRecordingOutput.PlaybackDeviceActivationException
                or CoreAudioAPIException { ErrorCode: DeviceInvalidated or DeviceNotFound }
                || !SameEndpoint(endpoint, resolve()) && error is ObjectDisposedException)
            {
                await Task.Delay(EndpointCheckInterval, token).ConfigureAwait(false);
            }
        }
    }

    private static bool SameEndpoint(string endpoint, string? other) =>
        string.Equals(endpoint, other, StringComparison.OrdinalIgnoreCase);
}
