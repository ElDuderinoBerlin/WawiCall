using Microsoft.Extensions.Logging;
using WawiCallPro.Interfaces.Office;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.Office.Tests;

[TestClass]
public sealed class TemporaryOutlookAttachmentTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DisposeRemovesTheStagingDirectoryWithOrWithoutAFile(bool writeFile)
    {
        var log = new WarningLog();
        string directory;
        using (var attachment = new TemporaryOutlookAttachment(log))
        {
            directory = Path.GetDirectoryName(attachment.FilePath)!;
            if (writeFile) File.WriteAllText(attachment.FilePath, "fixture");
        }
        Assert.IsFalse(Directory.Exists(directory));
        Assert.IsEmpty(log.Entries);
    }

    [TestMethod]
    public void LockedFileLogsOneRedactedWarningAndPreservesTheOriginalFailure()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Windows file sharing semantics are required.");
        var log = new WarningLog();
        var attachment = new TemporaryOutlookAttachment(log);
        var failure = new MailException(MailFailure.Conflict);
        try
        {
            using var locked = new FileStream(attachment.FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var observed = Assert.ThrowsExactly<MailException>(() =>
            {
                using (attachment) { throw failure; }
            });
            Assert.AreSame(failure, observed);
            Assert.AreEqual((LogLevel.Warning, OperationEvent.OutlookAttachmentCleanupFailed), log.Entries.Single());
        }
        finally { attachment.Dispose(); }
        Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(attachment.FilePath)));
    }

    private sealed class WarningLog : ILogger
    {
        public List<(LogLevel, OperationEvent)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Assert.IsNull(exception);
            Assert.IsTrue(OperationEvents.TryGetEvent(state, out var operation));
            Assert.AreEqual(nameof(OperationEvent.OutlookAttachmentCleanupFailed), formatter(state, exception));
            Entries.Add((logLevel, operation));
        }
    }
}
