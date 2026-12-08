using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Dashboard;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Notifications;
using Accommodation.Contracts.Settings;
using Accommodation.Contracts.Workers;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>
/// The worker module's profile gaps: lookup by identity number and bed code, documents restricted to Workers.ViewSensitive,
/// identity-expiry alerts from the sweep, employer contacts, and the dashboard's site and employer filters.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class WorkerProfileTests(ApiFactory factory)
{
    [Fact]
    public async Task Workers_are_found_by_identity_suffix_and_bed_code_and_flagged_when_the_id_expires()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);                      // ViewSensitive: sees full IDs
        var noor = await factory.AsAsync(TestUsers.Noor);                          // clerk: Workers.View only, masked
        var employer = (await faisal.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == "ALR");
        var number = $"WP{Guid.NewGuid():N}"[..12];
        var nationalId = $"26{Random.Shared.NextInt64(10_000_000, 99_999_999)}";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var worker = await (await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, number, "Profile Worker", "Indian", nationalId, null, null, today.AddDays(10), WorkerCategory.Skilled, WorkShift.Night), Guid.NewGuid().ToString())).ReadAsync<WorkerDto>();
        Assert.Equal(today.AddDays(10), worker.NationalIdExpiry);
        Assert.Equal(WorkShift.Night, worker.Shift);

        // Lookup by the full ID and by its last four digits (what a masked list shows), as well as by name.
        Assert.Contains((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={nationalId}")).Items, w => w.Id == worker.Id);
        Assert.Contains((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={nationalId[^4..]}")).Items, w => w.Id == worker.Id);
        Assert.Empty((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={nationalId[..3]}")).Items.Where(w => w.Id == worker.Id));

        // House the worker, then find them by bed code and by "B1 / room / bed".
        var b1 = await faisal.BuildingAsync("B1");
        var bed = (await faisal.SnapshotAsync(b1.Id)).Beds.First(b => b.Status == BedStatus.Available);
        var room = (await faisal.SnapshotAsync(b1.Id)).Rooms.Single(r => r.Id == bed.RoomId);
        using var housed = await faisal.PostAsync($"api/workers/{worker.Id}/bed", new AssignBedRequest(bed.Id), Guid.NewGuid().ToString());
        Assert.True(housed.IsSuccessStatusCode, await housed.Content.ReadAsStringAsync());
        Assert.Contains((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={Uri.EscapeDataString($"B1 / {room.Number} / {bed.Code}")}")).Items, w => w.Id == worker.Id);
        Assert.Contains((await faisal.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={Uri.EscapeDataString($"B1/{room.Number}/{bed.Code}")}")).Items, w => w.Id == worker.Id);
        // A building-scoped clerk sees housed workers only and masked IDs, yet can still look one up by the visible last digits.
        Assert.Contains((await noor.GetAsync<PagedResult<WorkerDto>>($"api/workers?search={nationalId[^4..]}")).Items, w => w.Id == worker.Id && w.NationalIdMasked);

        // The expiry filter uses the configured window (30 days by default).
        var expiring = await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?identityExpiring=true&take=200");
        Assert.Contains(expiring.Items, w => w.Id == worker.Id);
        Assert.All(expiring.Items, w => Assert.True(w.NationalIdExpiry is not null && w.NationalIdExpiry <= today.AddDays(30)));

        // The sweep raises one notification per worker and expiry date to the building's worker editors (Faisal), deduplicated.
        using (var scope = factory.Services.CreateScope())
        {
            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            await notifications.SweepAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            await notifications.SweepAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        }
        var inbox = await faisal.GetAsync<PagedResult<NotificationDto>>("api/notifications?take=200");
        var mine = inbox.Items.Where(n => n.Type == NotificationType.IdentityExpiring && n.Body.Contains(number)).ToList();
        Assert.Single(mine);
        Assert.Contains("expires in 10 days", mine[0].Title);
    }

    [Fact]
    public async Task Documents_are_stored_privately_and_shown_only_to_sensitive_viewers()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);                      // Workers.Edit + ViewSensitive
        var noor = await factory.AsAsync(TestUsers.Noor);                          // Workers.View, no ViewSensitive
        var worker = (await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?buildingCode=B1&take=1")).Items[0];
        var pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n%fake document for tests\n%%EOF");

        using var created = await faisal.PostAsync($"api/workers/{worker.Id}/documents",
            new UploadWorkerDocumentRequest(Convert.ToBase64String(pdf), "application/pdf", "iqama.pdf"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var doc = await created.ReadAsync<WorkerDocumentDto>();
        Assert.Equal("iqama.pdf", doc.FileName);
        Assert.Equal(pdf.Length, doc.SizeBytes);
        Assert.Equal(TestUsers.Faisal.FullName, doc.UploadedBy);

        using var badType = await faisal.PostAsync($"api/workers/{worker.Id}/documents",
            new UploadWorkerDocumentRequest(Convert.ToBase64String(pdf), "application/zip", "x.zip"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);

        var listed = await faisal.GetAsync<List<WorkerDocumentDto>>($"api/workers/{worker.Id}/documents");
        Assert.Contains(listed, d => d.Id == doc.Id);
        using var content = await faisal.GetAsync($"api/workers/{worker.Id}/documents/{doc.Id}/content");
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        Assert.Equal("application/pdf", content.Content.Headers.ContentType?.MediaType);
        Assert.Equal(pdf, await content.Content.ReadAsByteArrayAsync());

        // Not a public file: nothing under /files serves it, and a viewer without the sensitive permission gets 403.
        var storage = factory.Services.GetRequiredService<AttachmentStorage>();
        Assert.Empty(Directory.Exists(storage.RootFullPath) ? Directory.GetFiles(storage.RootFullPath, "*", SearchOption.AllDirectories).Where(f => f.Contains(doc.Id.ToString("N"))) : []);
        Assert.Single(Directory.GetFiles(storage.PrivateRootFullPath, "*", SearchOption.AllDirectories).Where(f => f.Contains(doc.Id.ToString("N"))));
        using var forbidden = await noor.GetAsync($"api/workers/{worker.Id}/documents");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var forbiddenContent = await noor.GetAsync($"api/workers/{worker.Id}/documents/{doc.Id}/content");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenContent.StatusCode);

        using var deleted = await faisal.DeleteAsync($"api/workers/{worker.Id}/documents/{doc.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.DoesNotContain(await faisal.GetAsync<List<WorkerDocumentDto>>($"api/workers/{worker.Id}/documents"), d => d.Id == doc.Id);
    }

    [Fact]
    public async Task Employer_contacts_and_the_identity_warning_window_are_saved()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var code = $"EC{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        using var created = await admin.PostAsync("api/employers", new SaveEmployerRequest(code, "Contacts Ltd", "Hassan Ali", "0501234567", "hassan@contacts.example"), Guid.NewGuid().ToString());
        var employer = await created.ReadAsync<EmployerDto>();
        Assert.Equal("Hassan Ali", employer.ContactName);
        Assert.Equal("hassan@contacts.example", employer.ContactEmail);
        using var badMail = await admin.PutAsJsonAsync($"api/employers/{employer.Id}", new SaveEmployerRequest(code, "Contacts Ltd", null, null, "not-an-address"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, badMail.StatusCode);
        Assert.Equal("0501234567", (await admin.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == code).ContactPhone);

        var settings = await admin.GetAsync<SystemSettingsDto>("api/settings");
        Assert.Equal(30, settings.NationalIdExpiryWarningDays);
        using var saved = await admin.PutAsJsonAsync("api/settings", new SaveSystemSettingsRequest(settings.ApproveReservations, settings.ApproveCheckIns, settings.ApproveTransfers,
            settings.ApproveCheckOuts, settings.ApproveMoveOuts, settings.ReservationExpiryHours, settings.OverContractPolicy, settings.ContractExpiryWarningDays,
            settings.AccessControlMode, settings.AccessControlBaseUrl, 45), ApiTestClient.Json);
        Assert.Equal(45, (await saved.ReadAsync<SystemSettingsDto>()).NationalIdExpiryWarningDays);
        using var restored = await admin.PutAsJsonAsync("api/settings", new SaveSystemSettingsRequest(settings.ApproveReservations, settings.ApproveCheckIns, settings.ApproveTransfers,
            settings.ApproveCheckOuts, settings.ApproveMoveOuts, settings.ReservationExpiryHours, settings.OverContractPolicy, settings.ContractExpiryWarningDays,
            settings.AccessControlMode, settings.AccessControlBaseUrl, 30), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
    }

    [Fact]
    public async Task Dashboard_filters_by_site_and_employer()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var all = await faisal.GetAsync<DashboardSummaryDto>("api/dashboard/summary");
        var main = await faisal.GetAsync<DashboardSummaryDto>("api/dashboard/summary?siteCode=MAIN");
        Assert.Equal(2, main.TotalBuildings);                                        // the seeded estate is one site
        Assert.Equal(80, main.TotalBeds);
        var nowhere = await faisal.GetAsync<DashboardSummaryDto>("api/dashboard/summary?siteCode=NOPE");
        Assert.Equal(0, nowhere.TotalBuildings);

        var employers = await faisal.GetAsync<List<EmployerDto>>("api/employers");
        var dlt = employers.Single(e => e.Code == "DLT");
        var byEmployer = await faisal.GetAsync<DashboardSummaryDto>($"api/dashboard/summary?employerId={dlt.Id}");
        Assert.Equal(all.TotalBeds, byEmployer.TotalBeds);                            // capacity is per building, not per employer
        Assert.True(byEmployer.OccupiedBeds > 0 && byEmployer.OccupiedBeds < all.OccupiedBeds);
        var housed = await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?take=200");
        Assert.Equal(housed.Items.Count(w => w.EmployerId == dlt.Id && w.BedId is not null), byEmployer.OccupiedBeds);
        Assert.Equal(dlt.ContractedBeds, byEmployer.ContractedBeds);
        Assert.Equal(dlt.ContractedBeds - byEmployer.OccupiedBeds, byEmployer.ContractualGap);
    }
}
