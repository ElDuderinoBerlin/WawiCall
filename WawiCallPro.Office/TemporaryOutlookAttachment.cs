using Microsoft.Extensions.Logging;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Office;

internal sealed class TemporaryOutlookAttachment(ILogger? logger) : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("wcp-mail-").FullName;

    internal string FilePath => Path.Combine(_directory, "attachment.bin");

    public void Dispose()
    {
        var failed = false;
        try { File.Delete(FilePath); }
        catch (DirectoryNotFoundException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failed = true; }

        try { Directory.Delete(_directory); }
        catch (DirectoryNotFoundException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failed = true; }

        if (failed && logger is not null) OperationEvents.Write(logger, OperationEvent.OutlookAttachmentCleanupFailed);
    }
}
