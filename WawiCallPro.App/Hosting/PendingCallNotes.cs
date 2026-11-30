using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.App.Hosting;

/// <summary>Retains notes under the Windows user and product profile while the communication database is unavailable.</summary>
internal sealed class PendingCallNotes(ApplicationPaths paths, ILogWindowService log)
{
    private string Root => Path.Combine(paths.RootDirectory, "call-notes-pending");

    internal void Stage(Guid callId, Guid noteId, string text)
    {
        var directory = CallDirectory(callId);
        Directory.CreateDirectory(directory);
        EnsureLocalDirectory(directory);
        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        var plaintext = Encoding.UTF8.GetBytes(text);
        try
        {
            var encrypted = ProtectedData.Protect(plaintext, Entropy(callId, noteId), DataProtectionScope.CurrentUser);
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(encrypted);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, EntryPath(callId, noteId), overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            File.Delete(temporary);
        }
    }

    internal async Task<ImmutableArray<CallNote>> DeliverAsync(ICallHistoryService history, CallHistory call, CancellationToken token)
    {
        var notes = call.Notes.ToBuilder();
        var callId = call.Call.Id;
        try
        {
            var directory = CallDirectory(callId);
            if (!Directory.Exists(directory)) return call.Notes;
            EnsureLocalDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(directory, "*.pending"))
            {
                token.ThrowIfCancellationRequested();
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)) continue;
                try
                {
                    var text = await ReadAsync(file, callId, id, token).ConfigureAwait(false);
                    var existing = notes.FirstOrDefault(note => note.Id == id);
                    if (existing?.Text != text)
                    {
                        var note = await history.SaveNoteAsync(callId, id, text, token).ConfigureAwait(false);
                        if (note.CallId != callId || note.Id != id) throw new InvalidOperationException("Unexpected note identity.");
                        if (existing is not null) notes.Remove(existing);
                        notes.Add(note);
                    }
                    Acknowledge(callId, id);
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    log.LogWarning("Lokal gesicherte Gesprächsnotiz bleibt zur späteren Übernahme erhalten.", error);
                }
            }
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            log.LogWarning("Lokal gesicherte Gesprächsnotizen konnten nicht gelesen werden.", error);
        }
        return notes.ToImmutable();
    }

    private static async Task<string> ReadAsync(string path, Guid callId, Guid noteId, CancellationToken token)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Unexpected link in pending call notes.");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            bufferSize: 4096, useAsync: true);
        if (stream.Length is <= 0 or > 1024 * 1024) throw new IOException("Invalid pending call note size.");
        var encrypted = new byte[stream.Length];
        await stream.ReadExactlyAsync(encrypted, token).ConfigureAwait(false);
        var plaintext = ProtectedData.Unprotect(encrypted, Entropy(callId, noteId), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(plaintext); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    internal void Acknowledge(Guid callId, Guid noteId)
    {
        try
        {
            var directory = CallDirectory(callId);
            if (!Directory.Exists(directory)) return;
            EnsureLocalDirectory(directory);
            File.Delete(EntryPath(callId, noteId));
        }
        catch (Exception error) { log.LogWarning("Die lokale Sicherung einer gespeicherten Gesprächsnotiz konnte nicht aufgeräumt werden.", error); }
    }

    private void EnsureLocalDirectory(string directory)
    {
        if (((File.GetAttributes(Root) | File.GetAttributes(directory)) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Unexpected link in pending call note directories.");
    }

    private string CallDirectory(Guid callId) => Path.Combine(Root, callId.ToString("N"));
    private string EntryPath(Guid callId, Guid noteId) => Path.Combine(CallDirectory(callId), $"{noteId:N}.pending");
    private static byte[] Entropy(Guid callId, Guid noteId) => Encoding.UTF8.GetBytes($"WawiCallPro/call-notes/v1/{callId:N}/{noteId:N}");
}
