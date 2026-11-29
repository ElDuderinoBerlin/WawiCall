using WawiCallPro.App.Hosting;
using WawiCallPro.Database;

namespace WawiCallPro.App.Tests;

[TestClass]
public sealed class PageOperationTests
{
    [TestMethod]
    public async Task ExpectedFailuresStayLocalAndTheNextActionCanRun()
    {
        using var owner = new Control();
        var messages = new List<string>();
        using var operation = new PageOperation(messages.Add, owner, showWaiting: false);
        var databaseFailure = new DatabaseOperationException(DatabaseErrorCode.MissingDatabase);

        await operation.RunAsync(_ => Task.FromCanceled(new CancellationToken(canceled: true)));
        await operation.RunAsync(_ => Task.FromException(databaseFailure));
        await operation.RunAsync(_ => Task.FromException(new NotSupportedException("private-provider-details")));

        var subsequentActionRan = false;
        await operation.RunAsync(_ => { subsequentActionRan = true; return Task.CompletedTask; });

        CollectionAssert.AreEqual(new[]
        {
            "Die Aktion wurde abgebrochen.",
            databaseFailure.Message,
            "Diese Funktion ist im aktiven Plugin noch nicht verfügbar."
        }, messages);
        Assert.IsTrue(subsequentActionRan);
        Assert.IsFalse(operation.IsRunning);
    }
}
