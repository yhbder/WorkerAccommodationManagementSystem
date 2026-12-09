using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Data;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Notifications;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class NotificationTests(ApiFactory factory)
{
    private string MailDir => Path.Combine(factory.AttachmentsRoot, "mail");

    private async Task<(int Notified, int Emailed, int Reports)> RunDispatcherAsync() =>
        await factory.Services.GetRequiredService<NotificationDispatcher>().RunOnceAsync(CancellationToken.None);

    private static async Task<List<NotificationDto>> InboxAsync(HttpClient http) =>
        (await http.GetAsync<PagedResult<NotificationDto>>("api/notifications?take=200")).Items.ToList();

    private IEnumerable<string> MailFiles() => Directory.Exists(MailDir) ? Directory.EnumerateFiles(MailDir, "*.eml") : [];

    [Theory]
    [InlineData(1, MovementType.CheckIn, "1 check-in movement awaits approval")]
    [InlineData(3, MovementType.Transfer, "3 transfer movements await approval")]
    [InlineData(2, MovementType.MoveOut, "2 move-out movements await approval")]
    public void Batch_approval_titles_agree_in_number(int count, MovementType type, string expected) =>
        Assert.Equal(expected, NotificationService.BulkTitle(count, type));

    [Fact]
    public async Task Assigning_a_request_notifies_the_technician_once_and_emails_a_copy()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var ali = await factory.AsAsync(TestUsers.Ali);
        var b1 = await faisal.BuildingAsync("B1");
        var technicians = await faisal.GetAsync<List<LookupDto>>("api/maintenance/technicians");
        var aliId = technicians.Single(t => t.Code == TestUsers.Ali.EmployeeNumber).Id;

        var created = await (await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, null, null, MaintenanceCategory.Electrical, MaintenancePriority.High, "Corridor socket sparking (notification test).", false, null), Guid.NewGuid().ToString()))
            .ReadAsync<MaintenanceRequestDto>();
        var before = (await InboxAsync(ali)).Count(n => n.Title.StartsWith(created.Number));

        (await faisal.PostAsync($"api/maintenance/{created.Id}/status", new ChangeMaintenanceStatusRequest(MaintenanceStatus.Assigned, aliId, null, null, null), Guid.NewGuid().ToString())).Dispose();
        // Re-assigning to the same technician is not a new event.
        (await faisal.PostAsync($"api/maintenance/{created.Id}/status", new ChangeMaintenanceStatusRequest(MaintenanceStatus.Assigned, aliId, "still yours", null, null), Guid.NewGuid().ToString())).Dispose();

        var inbox = await InboxAsync(ali);
        var mine = inbox.Where(n => n.Title.StartsWith(created.Number)).ToList();
        Assert.Equal(before + 1, mine.Count);
        var n = mine[0];
        Assert.Equal(NotificationType.RequestAssigned, n.Type);
        Assert.Equal($"/maintenance/{created.Id}", n.Link);
        Assert.Null(n.ReadAt);
        Assert.Equal(NotificationEmailStatus.Pending, n.EmailStatus);
        // The office app renders the text from its code and arguments in the user's language; the English title stays the fallback.
        Assert.Equal("RequestAssigned", n.Code);
        Assert.Equal(created.Number, n.Args![0]);
        Assert.Equal("@MaintenancePriority.High", n.Args[3]);

        // Unread count, mark read, and the dispatcher writes the e-mail copy to the pickup folder.
        var unread = await ali.GetAsync<UnreadCountDto>("api/notifications/unread-count");
        Assert.True(unread.Unread >= 1);
        using var read = await ali.PostAsync($"api/notifications/{n.Id}/read", new { });
        Assert.NotNull((await read.ReadAsync<NotificationDto>()).ReadAt);

        var filesBefore = MailFiles().Count();
        await RunDispatcherAsync();
        var after = (await InboxAsync(ali)).Single(x => x.Id == n.Id);
        Assert.Equal(NotificationEmailStatus.Sent, after.EmailStatus);
        Assert.True(MailFiles().Count() > filesBefore, "the pickup folder should hold the e-mail");
        var contents = await Task.WhenAll(MailFiles().Select(f => File.ReadAllTextAsync(f)));
        Assert.Contains(contents, c => c.Contains(TestUsers.Ali.Email) && c.Contains(created.Number));

        // Another user cannot read Ali's notification.
        using var denied = await faisal.PostAsync($"api/notifications/{n.Id}/read", new { });
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Fact]
    public async Task The_overdue_sweep_notifies_once_per_request()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var ali = await factory.AsAsync(TestUsers.Ali);
        var b1 = await faisal.BuildingAsync("B1");
        var technicians = await faisal.GetAsync<List<LookupDto>>("api/maintenance/technicians");
        var aliId = technicians.Single(t => t.Code == TestUsers.Ali.EmployeeNumber).Id;

        var created = await (await faisal.PostAsync("api/maintenance",
            new CreateMaintenanceRequest(b1.Id, null, null, MaintenanceCategory.Plumbing, MaintenancePriority.Urgent, "Burst pipe in the laundry (overdue test).", false, null), Guid.NewGuid().ToString()))
            .ReadAsync<MaintenanceRequestDto>();
        (await faisal.PostAsync($"api/maintenance/{created.Id}/status", new ChangeMaintenanceStatusRequest(MaintenanceStatus.Assigned, aliId, null, null, null), Guid.NewGuid().ToString())).Dispose();

        // Push the due time into the past, then sweep twice.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.MaintenanceRequests.Where(r => r.Id == created.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.DueAt, DateTimeOffset.UtcNow.AddHours(-3)));
        }
        await RunDispatcherAsync();
        await RunDispatcherAsync();

        var overdue = (await InboxAsync(ali)).Where(n => n.Type == NotificationType.RequestOverdue && n.Link == $"/maintenance/{created.Id}").ToList();
        var single = Assert.Single(overdue);
        Assert.Contains("overdue", single.Title);

        // Faisal (not the technician) is not told about an assigned request.
        Assert.DoesNotContain(await InboxAsync(faisal), n => n.Type == NotificationType.RequestOverdue && n.Link == $"/maintenance/{created.Id}");
    }

    [Fact]
    public async Task A_movement_needing_approval_notifies_approvers_but_not_the_requester_and_the_decision_goes_back()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);

        // Turn on approval for reservations for the duration of the test.
        var settings = await admin.GetAsync<Accommodation.Contracts.Settings.SystemSettingsDto>("api/settings");
        async Task SetApproval(bool on) =>
            (await admin.PutAsJsonAsync("api/settings", new Accommodation.Contracts.Settings.SaveSystemSettingsRequest(on, settings.ApproveCheckIns, settings.ApproveTransfers,
                settings.ApproveCheckOuts, settings.ApproveMoveOuts, settings.ReservationExpiryHours, settings.OverContractPolicy, settings.ContractExpiryWarningDays), ApiTestClient.Json)).Dispose();
        await SetApproval(true);
        Guid? movementId = null;
        try
        {
            var b1 = await faisal.BuildingAsync("B1");
            var snapshot = await faisal.SnapshotAsync(b1.Id);
            var bed = snapshot.Beds.First(b => b.Status == BedStatus.Available);
            var worker = await faisal.UnhousedWorkerAsync();

            var m = await (await faisal.PostAsync("api/movements",
                new RequestMovementRequest(MovementType.Reservation, worker.Id, bed.Id, "Notification test", null, DateTimeOffset.UtcNow.AddHours(6)), Guid.NewGuid().ToString()))
                .ReadAsync<MovementDto>();
            movementId = m.Id;
            Assert.Equal(MovementStatus.Requested, m.Status);

            var toAdmin = (await InboxAsync(admin)).Where(n => n.Type == NotificationType.MovementApprovalRequested && n.Link == $"/movements/{m.Id}").ToList();
            Assert.Single(toAdmin);
            Assert.DoesNotContain(await InboxAsync(faisal), n => n.Type == NotificationType.MovementApprovalRequested && n.Link == $"/movements/{m.Id}");

            using var rejected = await admin.PostAsync($"api/movements/{m.Id}/reject", new DecideMovementRequest("No beds for this employer this week"), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var decided = Assert.Single((await InboxAsync(faisal)).Where(n => n.Type == NotificationType.MovementDecided && n.Link == $"/movements/{m.Id}"));
            Assert.Contains("rejected", decided.Title);
            Assert.Contains("No beds for this employer", decided.Body);

            // Mark-all clears the requester's inbox.
            (await faisal.PostAsync("api/notifications/read-all", new { })).Dispose();
            Assert.Equal(0, (await faisal.GetAsync<UnreadCountDto>("api/notifications/unread-count")).Unread);
        }
        finally
        {
            await SetApproval(settings.ApproveReservations);
        }
    }

    [Fact]
    public async Task Users_can_switch_the_email_copy_off()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);
        var prefs = await noor.GetAsync<MyPreferencesDto>("api/me/preferences");
        Assert.True(prefs.EmailNotifications);
        using var off = await noor.PutAsJsonAsync("api/me/preferences", new UpdateMyPreferencesRequest(false), ApiTestClient.Json);
        Assert.False((await off.ReadAsync<MyPreferencesDto>()).EmailNotifications);
        using var on = await noor.PutAsJsonAsync("api/me/preferences", new UpdateMyPreferencesRequest(true), ApiTestClient.Json);
        Assert.True((await on.ReadAsync<MyPreferencesDto>()).EmailNotifications);
    }

    [Fact]
    public async Task A_report_schedule_is_validated_run_on_demand_and_delivered_with_an_attachment()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var sami = await factory.AsAsync(TestUsers.Sami);

        using var noRecipients = await faisal.PostAsync("api/reports/schedules",
            new SaveReportScheduleRequest("occupancy", "Daily occupancy", null, "pdf", [], ScheduleFrequency.Daily, null, null, new TimeOnly(7, 0)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, noRecipients.StatusCode);
        Assert.Contains("Recipients", (await noRecipients.ReadProblemAsync()).Errors.Keys);

        using var unknown = await faisal.PostAsync("api/reports/schedules",
            new SaveReportScheduleRequest("nope", "Nope", null, "pdf", ["ops@test.local"], ScheduleFrequency.Daily, null, null, new TimeOnly(7, 0)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        using var created = await faisal.PostAsync("api/reports/schedules",
            new SaveReportScheduleRequest("maintenance", "Weekly open maintenance for B1", new Dictionary<string, string> { ["buildingCode"] = "B1", ["status"] = "New" }, "xlsx",
                ["ops@test.local", "camp@test.local"], ScheduleFrequency.Weekly, DayOfWeek.Sunday, null, new TimeOnly(6, 30)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var s = await created.ReadAsync<ReportScheduleDto>();
        Assert.Equal(["ops@test.local", "camp@test.local"], s.Recipients);
        Assert.Equal("B1", s.Parameters["buildingCode"]);
        Assert.NotNull(s.NextRunAt);
        Assert.True(s.NextRunAt > DateTimeOffset.UtcNow);
        Assert.Equal(DayOfWeek.Sunday, TimeZoneInfo.ConvertTime(s.NextRunAt!.Value, TimeZoneInfo.Local).DayOfWeek);

        // A schedule needs the report's own permissions too: technicians cannot schedule the contracts report.
        using var forbidden = await sami.PostAsync("api/reports/schedules",
            new SaveReportScheduleRequest("contracts", "Contracts", null, "pdf", ["ops@test.local"], ScheduleFrequency.Daily, null, null, new TimeOnly(7, 0)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var filesBefore = MailFiles().Count();
        using var ran = await faisal.PostAsync($"api/reports/schedules/{s.Id}/run", new { });
        Assert.Equal(HttpStatusCode.OK, ran.StatusCode);
        var afterRun = await ran.ReadAsync<ReportScheduleDto>();
        Assert.True(afterRun.LastRunSucceeded, afterRun.LastResult);
        Assert.Contains(".xlsx", afterRun.LastResult);
        Assert.Equal(s.NextRunAt, afterRun.NextRunAt);
        Assert.True(MailFiles().Count() > filesBefore);
        // The newest .eml is the report mail: both recipients and the attached workbook (headers may be folded or encoded).
        var newest = MailFiles().OrderByDescending(File.GetLastWriteTimeUtc).First();
        var mail = (await File.ReadAllTextAsync(newest)).Replace("\r\n ", "").Replace("\r\n\t", "");
        Assert.Contains("ops@test.local", mail);
        Assert.Contains("camp@test.local", mail);
        Assert.Contains("maintenance-B1", mail);                        // attachment file name
        Assert.Contains("spreadsheetml", mail);                        // attachment content type

        // Deactivate: no next run; the dispatcher leaves it alone.
        using var updated = await faisal.PutAsJsonAsync($"api/reports/schedules/{s.Id}",
            new SaveReportScheduleRequest("maintenance", "Weekly open maintenance for B1", s.Parameters, "csv", s.Recipients, ScheduleFrequency.Monthly, null, 15, new TimeOnly(6, 30), IsActive: false), ApiTestClient.Json);
        var inactive = await updated.ReadAsync<ReportScheduleDto>();
        Assert.False(inactive.IsActive);
        Assert.Null(inactive.NextRunAt);
        Assert.Equal(15, inactive.DayOfMonth);

        using var deleted = await faisal.DeleteAsync($"api/reports/schedules/{s.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Contract_expiry_sweep_warns_contract_viewers_once_per_end_date()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        await RunDispatcherAsync();
        await RunDispatcherAsync();
        var warnings = (await InboxAsync(faisal)).Where(n => n.Type == NotificationType.ContractExpiring).ToList();
        Assert.NotEmpty(warnings);                                            // the seed has a contract ending within the warning window
        Assert.Equal(warnings.Count, warnings.Select(w => w.Title).Distinct().Count());
    }
}
