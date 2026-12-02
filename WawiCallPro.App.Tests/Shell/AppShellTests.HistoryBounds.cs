using System.Collections.Immutable;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Columns;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraGrid.Views.Grid.ViewInfo;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Common;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task HistoryLoadsAllInternalPagesAndFindsLateRowsWithoutLosingSelectionOrDraft() => RunStaAsync(async () =>
    {
        var source = new PagedHistory(1003);
        var late = source.Calls[0];
        var afterFirst = source.Calls[503];
        var afterSecond = source.Calls[3];
        var incoming = source.Calls[^1] with { Id = Guid.NewGuid(), StartedAtUtc = source.Calls[^1].StartedAtUtc.AddSeconds(1) };
        source.BeforePage = (query, _) =>
        {
            if (query.After is not null)
            {
                source.Calls = [incoming, .. source.Calls];
                source.BeforePage = null;
            }
            return Task.CompletedTask;
        };
        using var page = new HistoryPage(source, new CallNotesSessionFactory(source)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click"); var view = Field<GridView>(page, "view");
        CollectionAssert.AreEqual(new CallHistoryCursor?[] { null, new(afterFirst.StartedAtUtc, afterFirst.Id), new(afterSecond.StartedAtUtc, afterSecond.Id) },
            source.Queries.Select(query => query.After).ToArray());
        Assert.IsTrue(source.Queries.All(query => query.Page.Offset == 0 && query.Page.Limit == 500)); Assert.AreEqual(1003, view.DataRowCount);
        CollectionAssert.AreEquivalent(source.Calls.Skip(1).Select(call => call.Id).ToArray(),
            Enumerable.Range(0, view.DataRowCount).Select(row => (Guid)view.GetRowCellValue(row, "Id")).ToArray());
        view.ApplyFindFilter("late-0"); Assert.AreEqual(1, view.DataRowCount);
        Assert.AreEqual(late.Id, view.GetRowCellValue(0, "Id"));
        view.ApplyFindFilter(""); await FocusHistoryCallAsync(page, late.Id);
        Field<MemoEdit>(page, "noteEdit").Text = "Entwurf auf später Abrufseite";
        await InvokeActionAsync(page, "Refresh_Click");
        Assert.AreEqual(1004, view.DataRowCount);
        Assert.AreEqual(late.Id, view.GetFocusedRowCellValue("Id"));
        Assert.AreEqual("Entwurf auf später Abrufseite", Field<MemoEdit>(page, "noteEdit").Text);
        await page.StopAsync();
    });

    [TestMethod]
    [DataRow(2026, 3, 29, 23)][DataRow(2026, 10, 25, 25)]
    public Task HistoryInclusiveLocalDayHonorsUtcBoundsOnRealSqlite(int year, int month, int day, int berlinHours) => WithWorkspace(async (workspace, services, _) =>
    {
        await workspace.Database.CreateAndMigrateAsync();
        var date = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date, TimeZoneInfo.Local));
        var end = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1), TimeZoneInfo.Local));
        if (TimeZoneInfo.Local.Id == "W. Europe Standard Time") Assert.AreEqual(TimeSpan.FromHours(berlinHours), end - start);
        var company = new Company(new(LexwareProductLine.Pro, "test-history", "1"), "Testmandant");
        await services.GetRequiredService<ICompanyRepository>().WriteAsync(new(company, null, start));
        var ids = new List<Guid>();
        foreach (var time in new[] { start.AddTicks(-1), start, end.AddTicks(-1), end })
        {
            var call = await services.GetRequiredService<ICallJournal>().BeginAsync(new() { Id = Guid.NewGuid(), Revision = 0, Company = company.Key,
                Direction = CallDirection.Incoming, State = CallState.Created, StartedAtUtc = time, StateChangedAtUtc = time,
                LocalAddress = new(NumberPresentation.Available, "030123456", "+4930123456", "23"),
                RemoteAddress = new(NumberPresentation.Withheld) });
            ids.Add(call.Id);
        }
        using var page = new HistoryPage(); page.Bind(workspace, null); CreateHandles(page);
        Field<DateEdit>(page, "fromEdit").DateTime = date; Field<DateEdit>(page, "toEdit").DateTime = date;
        await InvokeActionAsync(page, "Refresh_Click"); var grid = Field<GridView>(page, "view"); Assert.AreEqual(2, grid.DataRowCount);
        CollectionAssert.AreEquivalent(new[] { ids[1], ids[2] }, Enumerable.Range(0, grid.DataRowCount).Select(row => (Guid)grid.GetRowCellValue(row, "Id")).ToArray());
        Assert.AreEqual("Unterdrückt", grid.GetRowCellValue(0, "Rufnummer"));
        Assert.AreEqual("Testmandant", grid.GetRowCellValue(0, "Mandant"));
        Assert.AreEqual(Environment.MachineName, grid.GetRowCellValue(0, "Rechner"));
        Assert.IsFalse(grid.Columns["WindowsBenutzer"].Visible);
        Assert.IsTrue(grid.Columns["WindowsBenutzer"].OptionsColumn.ShowInCustomizationForm);
        Assert.IsFalse(string.IsNullOrWhiteSpace(grid.GetRowCellValue(0, "WindowsBenutzer") as string));
        CollectionAssert.AreEqual(new[] { "Beginn", "Richtung", "Rufnummer", "Mandant", "Rechner", "Zustand", "Dauer", "Playback" },
            grid.VisibleColumns.Select(column => column.FieldName).ToArray());
        CollectionAssert.AreEquivalent(new[]
        {
            "WindowsBenutzer", "Angenommen", "Ende", "Endgrund", "StateChangedAt",
            "LocalOriginalValue", "LocalE164", "LocalExtension", "LocalPresentation",
            "RemoteOriginalValue", "RemoteE164", "RemoteExtension", "RemotePresentation",
            "Id", "CompanyId", "WorkstationId", "Revision", "WriteVersion"
        }, grid.Columns.Where(column => !column.Visible && column.OptionsColumn.ShowInCustomizationForm)
            .Select(column => column.FieldName).ToArray());
        Assert.AreEqual((await workspace.History.GetCallAsync(ids[2]))!.Storage!.CompanyId, grid.GetRowCellValue(0, "CompanyId"));
        Assert.IsInstanceOfType<Guid>(grid.GetRowCellValue(0, "CompanyId"));
        Assert.AreEqual(1L, grid.GetRowCellValue(0, "WriteVersion"));
        Assert.AreEqual(0L, grid.GetRowCellValue(0, "Revision"));
        Assert.AreEqual("+4930123456", grid.GetRowCellValue(0, "LocalE164"));
        Assert.AreEqual("23", grid.GetRowCellValue(0, "LocalExtension"));
        Assert.AreEqual("Unterdrückt", grid.GetRowCellValue(0, "RemotePresentation"));
        Assert.IsNull(grid.GetRowCellValue(0, "RemoteOriginalValue"));

        using var legacy = new HistoryPage();
        CreateHandles(legacy);
        var legacyView = Field<GridView>(legacy, "view");
        foreach (var field in new[] { "Mandant", "Rechner", "WindowsBenutzer", "Angenommen", "Ende", "Endgrund" })
            legacyView.Columns.Remove(legacyView.Columns[field]);
        legacyView.OptionsLayout.Columns.StoreAllOptions = true;
        grid.OptionsLayout.Columns.StoreAllOptions = true;
        legacyView.Columns["Rufnummer"].Width = 219;
        using var legacyLayout = new MemoryStream();
        legacyView.SaveLayoutToStream(legacyLayout);
        legacyLayout.Position = 0;
        grid.RestoreLayoutFromStream(legacyLayout);
        Assert.AreEqual(219, grid.Columns["Rufnummer"].Width);
        Assert.IsTrue(grid.Columns["Mandant"].Visible);
        Assert.IsTrue(grid.Columns["Rechner"].Visible);
        await page.StopAsync();
    });

    [TestMethod]
    public Task HistoryColumnLayoutSurvivesReopeningWithoutSessionFilters() => WithWorkspace((workspace, _, _) =>
    {
        var key = @"Software\WawiCallPro.Tests\Grids\" + Guid.NewGuid().ToString("N");
        var state = new AppUiState(workspace.Application, new(false), key);
        try
        {
            using (var page = new HistoryPage())
            {
                page.Bind(workspace, state);
                CreateHandles(page);
                var view = Field<GridView>(page, "view");
                Assert.IsTrue(view.OptionsMenu.EnableColumnMenu);
                Assert.IsTrue(view.OptionsCustomization.AllowColumnMoving);
                Assert.IsTrue(view.OptionsCustomization.AllowColumnResizing);
                const int narrowWidth = 48;
                foreach (GridColumn column in view.Columns)
                {
                    Assert.IsTrue(column.OptionsColumn.AllowSize, column.FieldName);
                    Assert.IsFalse(column.OptionsColumn.FixedWidth, column.FieldName);
                    Assert.AreEqual(0, column.MaxWidth, column.FieldName);
                    Assert.AreEqual(10, column.MinWidth, column.FieldName);
                    column.Width = narrowWidth;
                    Assert.AreEqual(narrowWidth, column.Width, column.FieldName);
                }
                view.Columns["LocalE164"].VisibleIndex = 1;
                view.Columns["LocalE164"].Width = 219;
                view.Columns["Rechner"].Visible = false;
                view.ActiveFilterString = "[Richtung] = 'Eingehend'";
                view.ApplyFindFilter("Sitzung");
                view.Columns["Mandant"].MinWidth = 90;
                view.Columns["Mandant"].Width = 110;
                view.Columns["Playback"].MinWidth = 28;
                view.Columns["Playback"].MaxWidth = 120;
                view.Columns["Playback"].Width = 120;
                Assert.AreEqual(120, view.Columns["Playback"].Width);
            }

            using var host = new FrmSettings();
            host.PrepareForBackgroundRun();
            host.ClientSize = new Size(1000, 650);
            using var reopened = new HistoryPage { Dock = DockStyle.Fill };
            reopened.Bind(workspace, state);
            host.Controls.Add(reopened);
            reopened.BringToFront();
            host.Show();
            CreateHandles(reopened);
            var restored = Field<GridView>(reopened, "view");
            Assert.AreEqual(1, restored.Columns["LocalE164"].VisibleIndex);
            Assert.AreEqual(219, restored.Columns["LocalE164"].Width);
            Assert.IsNull(restored.AutoFillColumn);
            foreach (GridColumn column in restored.Columns)
            {
                var expected = column.FieldName switch { "LocalE164" => 219, "Mandant" => 110, "Playback" => 120, _ => 48 };
                Assert.AreEqual(expected, column.Width, column.FieldName);
                Assert.AreEqual(10, column.MinWidth, column.FieldName);
                Assert.AreEqual(0, column.MaxWidth, column.FieldName);
            }
            using var enlargedFont = new Font(reopened.Font.FontFamily, 15);
            reopened.Font = enlargedFont;
            foreach (GridColumn column in restored.Columns) column.Width = 48;
            host.ClientSize = new Size(920, 600);
            foreach (GridColumn column in restored.Columns) Assert.AreEqual(48, column.Width, column.FieldName);
            foreach (GridColumn column in restored.VisibleColumns) Assert.AreEqual(48, column.VisibleWidth, column.FieldName);
            Assert.IsFalse(restored.Columns["Rechner"].Visible);
            Assert.IsTrue(restored.Columns["Rechner"].OptionsColumn.ShowInCustomizationForm);
            var playback = restored.Columns["Playback"];
            Assert.AreEqual(FixedStyle.None, playback.Fixed);
            playback.Width = 75;
            Assert.AreEqual(75, playback.VisibleWidth);
            var gridWidth = restored.GridControl.ClientSize.Width;
            var hasPlaybackResizeEdge = Enumerable.Range(1, 50).Any(y =>
                Enumerable.Range(0, gridWidth).Any(x =>
                    restored.CalcHitInfo(new Point(x, y)) is { HitTest: GridHitTest.ColumnEdge } hit && hit.Column == playback));
            Assert.IsTrue(hasPlaybackResizeEdge, "Die Aufnahmespalte muss einen erreichbaren Ziehgriff haben.");
            Assert.IsTrue(string.IsNullOrEmpty(restored.ActiveFilterString));
            Assert.IsTrue(string.IsNullOrEmpty(restored.FindFilterText));
            Assert.AreEqual(0, restored.DataRowCount);
            restored.Columns["Beginn"].Width = 205;
            restored.Columns["Rufnummer"].Width = 80;
            var output = Path.Combine(RenderOutput(), "history-layout");
            Directory.CreateDirectory(output);
            using var bitmap = new Bitmap(reopened.Width, reopened.Height);
            reopened.DrawToBitmap(bitmap, reopened.ClientRectangle);
            bitmap.Save(Path.Combine(output, $"history-column-layout-empty-{typeof(HistoryPage).Assembly.GetName().Name}.png"));
        }
        finally { state.Reset(); }
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HistoryInvalidRangeAndEmptyResultsRemainExplicit() => RunStaAsync(async () =>
    {
        var source = new PagedHistory(1); var log = new LogWindowService();
        using var page = new HistoryPage(source, new CallNotesSessionFactory(source), log); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click"); var view = Field<GridView>(page, "view"); var queries = source.Queries.Count;
        Field<DateEdit>(page, "fromEdit").DateTime = DateTime.Today.AddDays(1); Field<DateEdit>(page, "toEdit").DateTime = DateTime.Today;
        await InvokeActionAsync(page, "Refresh_Click"); Assert.AreEqual(queries, source.Queries.Count); Assert.AreEqual(1, view.DataRowCount);
        Assert.Contains("Beginn", log.Drain().Single().Message);
        Field<DateEdit>(page, "fromEdit").DateTime = DateTime.Today; source.Calls = [];
        await InvokeActionAsync(page, "Refresh_Click"); Assert.AreEqual(0, view.DataRowCount);
        Assert.AreEqual("", Field<MemoEdit>(page, "detailsEdit").Text); Assert.IsFalse(Field<SimpleButton>(page, "saveNoteButton").Enabled);
        await page.StopAsync();
    });

    [TestMethod]
    public Task HistoryUnknownNumberAndMissingStoredAssociationStayExplicit() => RunStaAsync(async () =>
    {
        var source = new PagedHistory(1); source.Calls[0] = source.Calls[0] with { RemoteAddress = new(NumberPresentation.Unknown) };
        using var page = new HistoryPage(source, new CallNotesSessionFactory(source)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click"); Assert.AreEqual("Unbekannt", Field<GridView>(page, "view").GetFocusedRowCellValue("Rufnummer"));
        var text = Field<MemoEdit>(page, "detailsEdit").Text; Assert.Contains("Keine Geschäftspartnerzuordnung gespeichert", text); Assert.Contains("Nicht gespeichert", text);
        Assert.IsFalse(Field<MemoEdit>(page, "noteEdit").Properties.ReadOnly); await page.StopAsync();
    });

    [TestMethod]
    public Task HistoryCancellationDuringSecondPageRetainsPreviousRowsAndDraft() => RunStaAsync(async () =>
    {
        var source = new PagedHistory(1); using var page = new HistoryPage(source, new CallNotesSessionFactory(source)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click"); var previous = source.Calls.Single().Id;
        Field<MemoEdit>(page, "noteEdit").Text = "Bleibt bei Abbruch";
        var many = new PagedHistory(501); source.Calls = [source.Calls[0], .. many.Calls];
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); CancellationToken captured = default;
        source.BeforePage = async (query, token) => { if (query.After is not null) { captured = token; entered.TrySetResult(); await release.Task; } };
        var loading = InvokeActionAsync(page, "Refresh_Click"); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stopping = page.StopAsync();
        try { Assert.IsTrue(captured.IsCancellationRequested); Assert.IsFalse(stopping.IsCompleted); }
        finally { release.TrySetResult(); }
        await stopping; await loading;
        Assert.AreEqual(1, Field<GridView>(page, "view").DataRowCount); Assert.AreEqual(previous, Field<GridView>(page, "view").GetFocusedRowCellValue("Id"));
        Assert.AreEqual("Bleibt bei Abbruch", Field<MemoEdit>(page, "noteEdit").Text); Assert.IsTrue(page.HasUnsavedNotes);
    });

    [TestMethod]
    public Task HistoryLateDetailReadCannotReplaceTheNewFocusedCall() => RunStaAsync(async () =>
    {
        var source = new HistoryNotesDouble(); using var page = new HistoryPage(source, new CallNotesSessionFactory(source)); CreateHandles(page);
        await InvokeActionAsync(page, "Refresh_Click");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BeforeRead = async _ => { entered.TrySetResult(); await release.Task; };
        var grid = Field<GridView>(page, "view"); grid.FocusedRowHandle = grid.LocateByValue("Id", source.Calls[1].Id);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); grid.FocusedRowHandle = grid.LocateByValue("Id", source.Calls[0].Id);
        release.TrySetResult(); await WaitForOperationAsync(page);
        Assert.AreEqual(source.Calls[0].Id, Field<Guid?>(page, "_selected")); Assert.IsFalse(Field<MemoEdit>(page, "noteEdit").Properties.ReadOnly);
        await page.StopAsync();
    });

    private sealed class PagedHistory : ICallHistoryService
    {
        internal CallSnapshot[] Calls;
        internal readonly List<CallHistoryQuery> Queries = [];
        internal Func<CallHistoryQuery, CancellationToken, Task>? BeforePage;
        internal PagedHistory(int count)
        {
            var start = new DateTimeOffset(DateTime.Today).ToUniversalTime();
            Calls = Enumerable.Range(0, count).Select(index => new CallSnapshot { Id = Guid.NewGuid(), Revision = 0, Direction = CallDirection.Incoming,
                State = CallState.Created, StartedAtUtc = start.AddSeconds(index), StateChangedAtUtc = start.AddSeconds(index),
                LocalAddress = new(NumberPresentation.Unknown), RemoteAddress = new(NumberPresentation.Available, "late-" + index) }).ToArray();
        }
        public async Task<Page<CallSnapshot>> GetCallsAsync(CallHistoryQuery query, CancellationToken token = default)
        {
            Queries.Add(query); if (BeforePage is not null) await BeforePage(query, token);
            var rows = Calls.Where(call => call.StartedAtUtc >= query.StartedFromUtc && call.StartedAtUtc < query.StartedToUtc
                && (query.After is not { } after || call.StartedAtUtc < after.StartedAtUtc
                    || call.StartedAtUtc == after.StartedAtUtc && call.Id.CompareTo(after.CallId) > 0))
                .OrderByDescending(call => call.StartedAtUtc).ThenBy(call => call.Id).ToArray();
            return new([.. rows.Skip(query.Page.Offset).Take(query.Page.Limit)], rows.Length > query.Page.Offset + query.Page.Limit);
        }
        public Task<CallHistory?> GetCallAsync(Guid id, CancellationToken token = default) => Task.FromResult<CallHistory?>(new() { Call = Calls.Single(call => call.Id == id) });
        public Task<CallNote> SaveNoteAsync(Guid id, Guid note, string text, CancellationToken token = default) => throw new AssertFailedException("No notes are saved by this fixture.");
    }
}
