using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Diagnostics;
using Accommodation.Contracts.Public;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>Field-app crash reports (POST api/client-logs, GET api/admin/client-logs) and the version gate (GET api/public/app-version).</summary>
[Collection(ApiCollection.Name)]
public sealed class ClientLogTests(ApiFactory factory)
{
    private static ClientLogRequest Report(string exception, string? screen = "/inventory/buildings") =>
        new("1.0", "1", "Android", "Pixel 7", "14", DateTimeOffset.UtcNow.AddMinutes(-3), exception, screen);

    [Fact]
    public async Task App_version_is_anonymous_and_comes_from_the_MobileApp_section()
    {
        // Without configuration the gate is open: minimum and latest are the first release and there is no link.
        var defaults = await factory.CreateClient().GetAsync<AppVersionDto>("api/public/app-version");
        Assert.Equal("1.0", defaults.MinimumVersion);
        Assert.Equal("1.0", defaults.LatestVersion);
        Assert.Null(defaults.DownloadUrl);
        Assert.Null(defaults.Message);

        // A second host on the same database with the section set, as appsettings.Production.json would.
        using var configured = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MobileApp:MinimumVersion"] = "1.2",
                ["MobileApp:LatestVersion"] = "1.4 ",
                ["MobileApp:DownloadUrl"] = "https://downloads.test.local/accommodation",
                ["MobileApp:Message"] = "Install the new version from the company portal."
            })));
        var dto = await configured.CreateClient().GetAsync<AppVersionDto>("api/public/app-version");
        Assert.Equal("1.2", dto.MinimumVersion);
        Assert.Equal("1.4", dto.LatestVersion);                 // trimmed
        Assert.Equal("https://downloads.test.local/accommodation", dto.DownloadUrl);
        Assert.Equal("Install the new version from the company portal.", dto.Message);
    }

    [Fact]
    public async Task A_crash_report_needs_a_signed_in_user_is_capped_and_is_listed_for_administrators_only()
    {
        using var anonymous = await factory.CreateClient().PostAsync("api/client-logs", Report("System.Exception: anonymous"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var ali = await factory.AsAsync(TestUsers.Ali);
        var marker = $"CRASH-{Guid.NewGuid():N}";
        var longText = $"System.InvalidOperationException: {marker}\n" + new string('x', 10_000);
        using var posted = await ali.PostAsync("api/client-logs", Report(longText));
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);

        // Technicians and camp managers are not administrators: the list is for the "*" permission only.
        using var aliList = await ali.GetAsync("api/admin/client-logs");
        Assert.Equal(HttpStatusCode.Forbidden, aliList.StatusCode);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        using var faisalList = await faisal.GetAsync("api/admin/client-logs?take=5");
        Assert.Equal(HttpStatusCode.Forbidden, faisalList.StatusCode);

        var admin = await factory.AsAsync(TestUsers.Admin);
        var logs = await admin.GetAsync<List<ClientLogDto>>("api/admin/client-logs?take=5");
        Assert.True(logs.Count <= 5);
        var mine = logs.First(l => l.Exception.Contains(marker));
        Assert.Equal(ClientLogRequest.MaxExceptionLength, mine.Exception.Length);   // capped, never rejected
        Assert.Equal(TestUsers.Ali.EmployeeNumber, mine.EmployeeNumber);
        Assert.Equal(TestUsers.Ali.FullName, mine.UserName);
        Assert.Equal("Android", mine.Platform);
        Assert.Equal("Pixel 7", mine.DeviceModel);
        Assert.Equal("/inventory/buildings", mine.LastScreen);
        Assert.Equal("1.0", mine.AppVersion);
        Assert.True(mine.ReceivedAt > mine.OccurredAt);
        Assert.Equal(logs[0].Id, logs.Max(l => l.Id));                                // newest first
    }

    [Fact]
    public async Task A_report_without_exception_text_or_version_is_rejected()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        using var empty = await ali.PostAsync("api/client-logs", Report("   "));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("Exception", (await empty.ReadProblemAsync()).Errors.Keys);

        using var noVersion = await ali.PostAsync("api/client-logs", Report("System.Exception: x") with { AppVersion = "" });
        Assert.Equal(HttpStatusCode.BadRequest, noVersion.StatusCode);
        Assert.Contains("AppVersion", (await noVersion.ReadProblemAsync()).Errors.Keys);
    }

    [Fact]
    public async Task Reports_older_than_the_retention_window_are_purged_by_the_dispatcher_pass()
    {
        long oldId, freshId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTimeOffset.UtcNow;
            var old = new ClientLog { ReceivedAt = now.AddDays(-ClientLog.RetentionDays - 1), OccurredAt = now.AddDays(-ClientLog.RetentionDays - 1), AppVersion = "0.9", Platform = "iOS", Exception = "old" };
            var fresh = new ClientLog { ReceivedAt = now.AddDays(-ClientLog.RetentionDays + 1), OccurredAt = now.AddDays(-ClientLog.RetentionDays + 1), AppVersion = "0.9", Platform = "iOS", Exception = "fresh" };
            db.ClientLogs.AddRange(old, fresh);
            await db.SaveChangesAsync();
            (oldId, freshId) = (old.Id, fresh.Id);
        }

        await factory.Services.GetRequiredService<NotificationDispatcher>().RunOnceAsync(CancellationToken.None);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Null(await db.ClientLogs.FindAsync(oldId));
            Assert.NotNull(await db.ClientLogs.FindAsync(freshId));
        }
    }
}
