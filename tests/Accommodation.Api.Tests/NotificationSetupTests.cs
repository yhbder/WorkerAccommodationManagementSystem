using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Data;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>
/// Setup › Notifications: the event catalogue with per-event channels, recipients, lead time and bilingual templates,
/// and My notifications for the signed-in user. Tests that change an event put it back with the reset endpoint.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class NotificationSetupTests(ApiFactory factory)
{
    private const string Setup = "api/setup/notifications";

    private static async Task<List<NotificationDto>> InboxAsync(HttpClient http) =>
        (await http.GetAsync<PagedResult<NotificationDto>>("api/notifications?take=200")).Items.ToList();

    private static async Task<NotificationEventDto> EventAsync(HttpClient admin, string key) =>
        (await admin.GetAsync<List<NotificationEventDto>>(Setup)).Single(e => e.Key == key);

    private static SaveNotificationEventRequest Request(NotificationEventDto e) =>
        new(e.Enabled, e.InApp, e.Email, e.Roles, e.UserIds, e.ToBuildingManagers, e.ToAssignedTechnician, e.ToRequester, e.LeadDays, e.Optional, e.SubjectEn, e.SubjectAr, e.BodyEn, e.BodyAr);

    private static async Task ResetAsync(HttpClient admin, string key)
    {
        using var r = await admin.PostAsync($"{Setup}/{key}/reset", new { });
        r.EnsureSuccessStatusCode();
    }

    private static async Task<MaintenanceRequestDto> RaiseRequestAsync(HttpClient by, Guid buildingId, string text) =>
        await (await by.PostAsync("api/maintenance", new CreateMaintenanceRequest(buildingId, null, null, MaintenanceCategory.Electrical, MaintenancePriority.High, text, false, null), Guid.NewGuid().ToString()))
            .ReadAsync<MaintenanceRequestDto>();

    [Fact]
    public void Templates_render_placeholders_in_the_recipient_language_with_English_fallback()
    {
        var values = new Dictionary<string, TemplateValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["Building"] = new("Building 1", "المبنى 1"),
            ["Number"] = new("MR-7")                                    // no Arabic value: English is used in both languages
        };
        Assert.Equal("MR-7 at Building 1", NotificationTemplates.Render("{Number} at {Building}", values, arabic: false));
        Assert.Equal("MR-7 في المبنى 1", NotificationTemplates.Render("{Number} في {Building}", values, arabic: true));
        Assert.Equal("MR-7 x", NotificationTemplates.Render("{Number} {Nope} x", values, arabic: true));   // unknown placeholder renders as nothing
        Assert.Equal("Hello", NotificationTemplates.Pick("Hello", null, arabic: true));                  // empty Arabic template falls back to English
        Assert.Equal("Hello", NotificationTemplates.Pick("Hello", "  ", arabic: true));
        Assert.Equal("مرحبا", NotificationTemplates.Pick("Hello", "مرحبا", arabic: true));
        Assert.Equal("Hello", NotificationTemplates.Pick("Hello", "مرحبا", arabic: false));
        Assert.Equal(["Nope"], NotificationTemplates.Unknown("{Number} {Nope} {number}", ["Number"]));
        Assert.Empty(NotificationTemplates.Unknown("plain text", []));
        Assert.Equal("المبنى 1", new TemplateValue("Building 1", "المبنى 1").For(arabic: true));
        Assert.Equal("Building 1", new TemplateValue("Building 1").For(arabic: true));
    }

    [Fact]
    public async Task The_catalogue_lists_every_event_with_its_defaults_and_needs_the_setup_permission()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);

        var events = await admin.GetAsync<List<NotificationEventDto>>(Setup);
        Assert.Equal(NotificationCatalog.All.Count, events.Count);
        Assert.Equal(events.Count, events.Select(e => e.Key).Distinct().Count());
        Assert.All(events, e => { Assert.NotEmpty(e.SubjectEn); Assert.NotEmpty(e.SubjectAr!); Assert.NotEmpty(e.BodyEn); Assert.NotEmpty(e.Placeholders); });

        var assigned = events.Single(e => e.Key == NotificationEvents.MaintenanceRequestAssigned);
        Assert.True(assigned.Enabled && assigned.InApp && assigned.Email && assigned.ToAssignedTechnician && assigned.SupportsTechnician);
        Assert.Empty(assigned.Roles);
        Assert.False(assigned.SupportsLeadDays);
        var contract = events.Single(e => e.Key == NotificationEvents.ContractExpiring);
        Assert.True(contract.SupportsLeadDays);
        Assert.Equal(60, contract.LeadDays);
        Assert.Equal("Contracts", contract.Category);
        Assert.Equal(NotificationType.ContractExpiring, contract.Type);

        // Seeded as rows, so the office can edit them; a Camp Manager holds no NotificationSetup permission.
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(events.Count, await scope.ServiceProvider.GetRequiredService<AppDbContext>().NotificationEventSettings.CountAsync());
        using var forbidden = await faisal.GetAsync(Setup);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var forbiddenPut = await faisal.PutAsJsonAsync($"{Setup}/{assigned.Key}", Request(assigned), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPut.StatusCode);
        using var unknown = await admin.PutAsJsonAsync($"{Setup}/NoSuchEvent", Request(assigned), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Editing_an_event_changes_its_channels_and_texts_and_reset_restores_the_defaults()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var ali = await factory.AsAsync(TestUsers.Ali);
        const string key = NotificationEvents.MaintenanceRequestAssigned;
        var original = await EventAsync(admin, key);
        try
        {
            async Task<string> Rejected(SaveNotificationEventRequest r)
            {
                using var resp = await admin.PutAsJsonAsync($"{Setup}/{key}", r, ApiTestClient.Json);
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
                return (await resp.ReadProblemAsync()).Errors.Keys.Single();
            }
            Assert.Equal("SubjectEn", await Rejected(Request(original) with { SubjectEn = "{Nope} assigned" }));
            Assert.Equal("BodyAr", await Rejected(Request(original) with { BodyAr = "{Unknown} نص" }));
            Assert.Equal("SubjectEn", await Rejected(Request(original) with { SubjectEn = " " }));
            Assert.Equal("Roles", await Rejected(Request(original) with { Roles = ["No Such Role"] }));
            Assert.Equal("UserIds", await Rejected(Request(original) with { UserIds = [Guid.NewGuid()] }));

            using var saved = await admin.PutAsJsonAsync($"{Setup}/{key}", Request(original) with
            {
                Email = false, SubjectEn = "TEST {RequestNumber} for {Technician}", SubjectAr = "تجربة {RequestNumber}", BodyEn = "Body at {Location}.", BodyAr = null
            }, ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var edited = await saved.ReadAsync<NotificationEventDto>();
            Assert.False(edited.Email);
            Assert.Equal("TEST {RequestNumber} for {Technician}", edited.SubjectEn);
            Assert.Equal(original.SubjectEn, edited.DefaultSubjectEn);
            Assert.Equal(TestUsers.Admin.FullName, edited.UpdatedBy);

            // Preview renders both languages with sample values and flags unknown placeholders.
            using var preview = await admin.PostAsync($"{Setup}/{key}/preview", new NotificationPreviewRequest("TEST {RequestNumber} {Nope}", null, "Body {Location}", "نص {Location}"));
            var p = await preview.ReadAsync<NotificationPreviewDto>();
            Assert.StartsWith("TEST MR-", p.SubjectEn);
            Assert.StartsWith("TEST MR-", p.SubjectAr);                    // no Arabic subject: English one is used
            Assert.StartsWith("نص ", p.BodyAr);
            Assert.Equal(["Nope"], p.UnknownPlaceholders);

            // The edited template drives the next notification; no e-mail copy is requested any more.
            var b1 = await faisal.BuildingAsync("B1");
            var technicians = await faisal.GetAsync<List<LookupDto>>("api/maintenance/technicians");
            var aliId = technicians.Single(t => t.Code == TestUsers.Ali.EmployeeNumber).Id;
            var mr = await RaiseRequestAsync(faisal, b1.Id, "Template test: flickering light.");
            (await faisal.PostAsync($"api/maintenance/{mr.Id}/status", new ChangeMaintenanceStatusRequest(MaintenanceStatus.Assigned, aliId, null, null, null), Guid.NewGuid().ToString())).Dispose();
            var n = Assert.Single((await InboxAsync(ali)).Where(x => x.Type == NotificationType.RequestAssigned && x.Link == $"/maintenance/{mr.Id}"));
            Assert.Equal($"TEST {mr.Number} for {TestUsers.Ali.FullName}", n.Title);
            Assert.StartsWith("Body at B1", n.Body);
            Assert.Equal(NotificationEmailStatus.NotRequested, n.EmailStatus);
        }
        finally
        {
            await ResetAsync(admin, key);
        }
        var restored = await EventAsync(admin, key);
        Assert.Equal(original.SubjectEn, restored.SubjectEn);
        Assert.Equal(original.BodyAr, restored.BodyAr);
        Assert.True(restored.Email);
    }

    [Fact]
    public async Task Recipients_follow_roles_named_users_and_the_user_mutes_of_an_optional_event()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var ali = await factory.AsAsync(TestUsers.Ali);
        var sami = await factory.AsAsync(TestUsers.Sami);
        var noor = await factory.AsAsync(TestUsers.Noor);
        const string key = NotificationEvents.MaintenanceRequestCreated;
        var original = await EventAsync(admin, key);
        var noorId = (await admin.GetAsync<PagedResult<UserDto>>($"api/admin/users?search={TestUsers.Noor.EmployeeNumber}")).Items.Single().Id;
        var b1 = await faisal.BuildingAsync("B1");
        try
        {
            // Every technician plus Noor by name; nobody through the building scope.
            using var saved = await admin.PutAsJsonAsync($"{Setup}/{key}", Request(original) with { Roles = ["Technician"], UserIds = [noorId], ToBuildingManagers = false, Optional = true }, ApiTestClient.Json);
            saved.EnsureSuccessStatusCode();

            var first = await RaiseRequestAsync(faisal, b1.Id, "Recipients test one.");
            async Task<int> Count(HttpClient who, MaintenanceRequestDto mr) => (await InboxAsync(who)).Count(n => n.Type == NotificationType.RequestCreated && n.Link == $"/maintenance/{mr.Id}");
            Assert.Equal(1, await Count(ali, first));
            Assert.Equal(1, await Count(sami, first));
            Assert.Equal(1, await Count(noor, first));
            Assert.Equal(0, await Count(faisal, first));                 // the person who raised it is never told about their own action
            Assert.Equal(0, await Count(admin, first));

            // Noor mutes the optional event; the next request skips her but still reaches the technicians.
            using var muted = await noor.PutAsJsonAsync("api/me/notification-preferences",
                new UpdateMyNotificationPreferencesRequest(true, null, [new MyNotificationPreferenceItem(key, false, false)]), ApiTestClient.Json);
            var prefs = await muted.ReadAsync<MyNotificationPreferencesDto>();
            var mine = prefs.Events.Single(e => e.EventKey == key);
            Assert.True(mine.Optional);
            Assert.False(mine.InApp);
            var second = await RaiseRequestAsync(faisal, b1.Id, "Recipients test two.");
            Assert.Equal(1, await Count(ali, second));
            Assert.Equal(0, await Count(noor, second));

            // A mandatory event ignores the mute.
            using var mandatory = await admin.PutAsJsonAsync($"{Setup}/{key}", Request(original) with { Roles = ["Technician"], UserIds = [noorId], ToBuildingManagers = false, Optional = false }, ApiTestClient.Json);
            mandatory.EnsureSuccessStatusCode();
            var third = await RaiseRequestAsync(faisal, b1.Id, "Recipients test three.");
            Assert.Equal(1, await Count(noor, third));
            Assert.False((await noor.GetAsync<MyNotificationPreferencesDto>("api/me/notification-preferences")).Events.Single(e => e.EventKey == key).Optional);
        }
        finally
        {
            await ResetAsync(admin, key);
            (await noor.PutAsJsonAsync("api/me/notification-preferences", new UpdateMyNotificationPreferencesRequest(true, null, [new MyNotificationPreferenceItem(key, true, true)]), ApiTestClient.Json)).Dispose();
        }
    }

    [Fact]
    public async Task Building_managers_are_resolved_for_the_affected_building_only()
    {
        // MaintenanceRequestCreated goes, by default, to the holders of Maintenance.Edit for the building: Ali (B1, B2),
        // Noor (B1, B2) and Faisal (all buildings) for a request in B2; Sami works in B1 only and the administrator raised it.
        var admin = await factory.AsAsync(TestUsers.Admin);
        var ali = await factory.AsAsync(TestUsers.Ali);
        var sami = await factory.AsAsync(TestUsers.Sami);
        var noor = await factory.AsAsync(TestUsers.Noor);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var b2 = await admin.BuildingAsync("B2");
        var mr = await RaiseRequestAsync(admin, b2.Id, "Scope test in B2.");
        async Task<int> Count(HttpClient who) => (await InboxAsync(who)).Count(n => n.Type == NotificationType.RequestCreated && n.Link == $"/maintenance/{mr.Id}");
        Assert.Equal(1, await Count(ali));
        Assert.Equal(1, await Count(noor));
        Assert.Equal(1, await Count(faisal));
        Assert.Equal(0, await Count(sami));
        Assert.Equal(0, await Count(admin));
        var n = (await InboxAsync(ali)).Single(x => x.Type == NotificationType.RequestCreated && x.Link == $"/maintenance/{mr.Id}");
        Assert.Equal($"New request {mr.Number} at B2", n.Title);
        Assert.Contains("reported by " + TestUsers.Admin.FullName, n.Body);
    }

    [Fact]
    public async Task The_daily_check_warns_about_bed_end_dates_within_the_lead_time_once()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Guid soonWorker, laterWorker;
        DateOnly? soonBefore, laterBefore;
        string soonNumber;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var housed = await db.Beds.Include(b => b.Worker).Include(b => b.Room).ThenInclude(r => r.Building)
                .Where(b => b.WorkerId != null && b.Room.Building.Code == "B1").OrderBy(b => b.Code).Take(2).ToListAsync();
            Assert.Equal(2, housed.Count);
            soonWorker = housed[0].Worker!.Id; soonBefore = housed[0].Worker!.ExpectedCheckOut; soonNumber = housed[0].Worker!.EmployeeNumber;
            laterWorker = housed[1].Worker!.Id; laterBefore = housed[1].Worker!.ExpectedCheckOut;
            housed[0].Worker!.ExpectedCheckOut = today.AddDays(5);       // inside the 7-day lead time
            housed[1].Worker!.ExpectedCheckOut = today.AddDays(30);      // outside it
            await db.SaveChangesAsync();
        }
        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
                await notifications.SweepAsync(DateTimeOffset.UtcNow, CancellationToken.None);
                await notifications.SweepAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            }
            var warnings = (await InboxAsync(admin)).Where(n => n.Type == NotificationType.BedEndDateApproaching).ToList();
            var soon = Assert.Single(warnings.Where(n => n.Link!.Contains(soonNumber)));
            Assert.Contains("ends in 5 days", soon.Title);
            Assert.Contains(today.AddDays(5).ToString("yyyy-MM-dd"), soon.Body);
            Assert.DoesNotContain(warnings, n => n.Body.Contains(today.AddDays(30).ToString("yyyy-MM-dd")));
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Workers.Where(w => w.Id == soonWorker).ExecuteUpdateAsync(s => s.SetProperty(w => w.ExpectedCheckOut, soonBefore));
            await db.Workers.Where(w => w.Id == laterWorker).ExecuteUpdateAsync(s => s.SetProperty(w => w.ExpectedCheckOut, laterBefore));
        }
    }

    [Fact]
    public async Task Users_choose_the_language_of_their_notifications()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var prefs = await ali.GetAsync<MyNotificationPreferencesDto>("api/me/notification-preferences");
        Assert.Null(prefs.PreferredLanguage);
        Assert.Equal(TestUsers.Ali.Email, prefs.Email);
        Assert.Contains(prefs.Events, e => e.EventKey == NotificationEvents.MaintenanceRequestAssigned && e.InAppAvailable && e.EmailAvailable && !e.Optional);

        using var bad = await ali.PutAsJsonAsync("api/me/notification-preferences", new UpdateMyNotificationPreferencesRequest(true, "fr", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using var arabic = await ali.PutAsJsonAsync("api/me/notification-preferences", new UpdateMyNotificationPreferencesRequest(true, "ar", null), ApiTestClient.Json);
        Assert.Equal("ar", (await arabic.ReadAsync<MyNotificationPreferencesDto>()).PreferredLanguage);
        try
        {
            var b1 = await faisal.BuildingAsync("B1");
            var aliId = (await faisal.GetAsync<List<LookupDto>>("api/maintenance/technicians")).Single(t => t.Code == TestUsers.Ali.EmployeeNumber).Id;
            var mr = await RaiseRequestAsync(faisal, b1.Id, "Language test.");
            (await faisal.PostAsync($"api/maintenance/{mr.Id}/status", new ChangeMaintenanceStatusRequest(MaintenanceStatus.Assigned, aliId, null, null, null), Guid.NewGuid().ToString())).Dispose();
            var n = Assert.Single((await InboxAsync(ali)).Where(x => x.Type == NotificationType.RequestAssigned && x.Link == $"/maintenance/{mr.Id}"));
            Assert.Equal($"{mr.Number} أُسند إليك", n.Title);
            Assert.Contains("الأولوية", n.Body);
        }
        finally
        {
            using var english = await ali.PutAsJsonAsync("api/me/notification-preferences", new UpdateMyNotificationPreferencesRequest(true, "en", null), ApiTestClient.Json);
            Assert.Null((await english.ReadAsync<MyNotificationPreferencesDto>()).PreferredLanguage);   // "en" is the default and stored as none
        }
    }
}
