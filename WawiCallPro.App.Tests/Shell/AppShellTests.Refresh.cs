using System.Reflection;
using DevExpress.XtraGrid.Views.Grid;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task HistoryRefreshesWithF5AndAfterAnEndedCallIsSaved() => WithWorkspace(async (workspace, services, _) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
        form.PrepareForBackgroundRun();
        form.Show();
        form.Navigate("history");
        var history = (HistoryPage)form.GetActiveDocumentView()!;
        await history.LoadAsync();
        var rows = Field<GridView>(history, "view");
        Assert.AreEqual(0, rows.DataRowCount);

        var first = await CreateWorkspaceCallAsync(services);
        Assert.IsTrue(SendShortcut(form, Keys.F5));
        await WaitForDialStateAsync(() => rows.DataRowCount == 1);
        Assert.AreEqual(first.Id, history.FocusedCallId);

        form.Navigate("home");
        var home = form.GetActiveDocumentView();
        var second = await CreateWorkspaceCallAsync(services);
        var now = DateTimeOffset.UtcNow;
        var ended = await services.GetRequiredService<ISipCallPersistence>().SaveAsync(second with
        {
            State = CallState.Ended, Revision = second.Revision + 1, StateChangedAtUtc = now, EndedAtUtc = now,
            EndReason = CallEndReason.Missed
        });
        typeof(MainForm).GetMethod("CompletedCall_Saved", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, [null, new CallChangedEventArgs(ended)]);
        await WaitForDialStateAsync(() => rows.DataRowCount == 2);
        Assert.AreSame(home, form.GetActiveDocumentView());
        Assert.AreEqual(first.Id, history.FocusedCallId);
        await form.PrepareToCloseAsync();
    });
}
