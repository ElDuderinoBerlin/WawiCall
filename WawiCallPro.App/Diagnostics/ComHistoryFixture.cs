#if WAWI_APP_TEST_HOOKS
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.Database.Contracts;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.History;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Diagnostics;

internal static class ComHistoryFixture
{
    internal static async Task SeedAsync(IServiceProvider services, string directory, LexwareProductLine productLine, CancellationToken token)
    {
        var company = new Company(new(productLine, "dummy-test-installation", "demo"), "JTL-Wawi – Testmandant");
        var excluded = new Company(new(productLine, "history-test", "excluded"), "Nicht freigegebener Testmandant");
        var companies = services.GetRequiredService<ICompanyRepository>();
        var calls = services.GetRequiredService<ICallRepository>();
        var origin = await services.GetRequiredService<ICallOriginProvider>().CaptureAsync(token);
        var start = new DateTimeOffset(2020, 6, 1, 0, 0, 0, TimeSpan.Zero);
        await companies.WriteAsync(new(company, null, start), token);
        await companies.WriteAsync(new(excluded, null, start), token);
        var newest = await AddCallAsync(company.Key, start.AddHours(12));
        var middle = await AddCallAsync(company.Key, start.AddHours(1));
        var oldest = await AddCallAsync(company.Key, start);
        var outside = await AddCallAsync(company.Key, start.AddDays(1));
        var foreign = await AddCallAsync(excluded.Key, start.AddHours(2));
        var unassigned = await AddCallAsync(null, start.AddHours(3));
        var manifest = JsonSerializer.Serialize(new { Newest = newest, Middle = middle, Oldest = oldest, Outside = outside, Foreign = foreign, Unassigned = unassigned });
        var path = Path.Combine(directory, "history-seeded.json");
        await File.WriteAllTextAsync(path + ".tmp", manifest, token);
        File.Move(path + ".tmp", path);

        async Task<Guid> AddCallAsync(CompanyKey? owner, DateTimeOffset started)
        {
            var call = new CallSnapshot
            {
                Id = Guid.NewGuid(), Revision = 1, Company = owner,
                Direction = CallDirection.Incoming, State = CallState.Ended,
                StartedAtUtc = started, StateChangedAtUtc = started.AddSeconds(25),
                AnsweredAtUtc = started.AddSeconds(5), EndedAtUtc = started.AddSeconds(25),
                EndReason = CallEndReason.Completed, LocalAddress = new(NumberPresentation.Unknown),
                RemoteAddress = new(NumberPresentation.Available, "5550100")
            };
            await calls.WriteAsync(new(call, null, [], [], origin), token);
            return call.Id;
        }
    }
}
#endif
