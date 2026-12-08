using System.Net;
using Accommodation.Contracts;
using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class PreventiveMaintenanceTests(ApiFactory factory)
{
    private const string Plans = "api/maintenance/preventive/plans";
    private const string Occurrences = "api/maintenance/preventive/occurrences";

    private static async Task<Guid> TechnicianIdAsync(HttpClient http, TestUser user) =>
        (await http.GetAsync<List<LookupDto>>("api/maintenance/technicians")).Single(t => t.Code == user.EmployeeNumber).Id;

    private static async Task<PreventivePlanDto> CreatePlanAsync(HttpClient http, string buildingCode, Guid technicianId, PreventiveFrequency frequency = PreventiveFrequency.Weekly, string? marker = null)
    {
        var building = await http.BuildingAsync(buildingCode);
        var body = new SavePreventivePlanRequest(
            marker ?? $"Test plan {Guid.NewGuid():N}", "created by the integration tests", MaintenanceCategory.HVAC,
            building.Id, null, "AC-01", frequency, 1, DateOnly.FromDateTime(DateTime.UtcNow), technicianId,
            ["Clean filters", "Check drain"], true);
        using var resp = await http.PostAsync(Plans, body, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return await resp.ReadAsync<PreventivePlanDto>();
    }

    private static Task<PagedResult<PreventiveOccurrenceListItemDto>> OccurrencesOfAsync(HttpClient http, Guid planId, bool? open = null) =>
        http.GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"{Occurrences}?{new PreventiveOccurrenceFilter { PlanId = planId, Open = open, Take = 50 }.ToQuery()}");

    [Fact]
    public async Task Create_plan_schedules_its_first_occurrence_and_is_idempotent()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var aliId = await TechnicianIdAsync(faisal, TestUsers.Ali);
        var b2 = await faisal.BuildingAsync("B2");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var body = new SavePreventivePlanRequest($"Idempotent plan {Guid.NewGuid():N}", null, MaintenanceCategory.Plumbing, b2.Id, null, null,
            PreventiveFrequency.Monthly, 1, today, aliId, ["Tank level", " ", "Pump pressure"], true);
        var key = Guid.NewGuid().ToString();

        using var first = await faisal.PostAsync(Plans, body, key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var plan = await first.ReadAsync<PreventivePlanDto>();
        Assert.Equal("B2", plan.BuildingCode);
        Assert.Equal("Ali Hassan", plan.TechnicianName);
        Assert.Equal(["Tank level", "Pump pressure"], plan.Checklist);          // blanks dropped
        Assert.Equal(new DateTimeOffset(today.ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero), plan.NextDueAt);
        Assert.Equal(1, plan.OpenOccurrences);

        using var replay = await faisal.PostAsync(Plans, body, key);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(plan.Id, (await replay.ReadAsync<PreventivePlanDto>()).Id);

        var occurrences = await OccurrencesOfAsync(faisal, plan.Id);
        var only = Assert.Single(occurrences.Items);
        Assert.Equal(PreventiveOccurrenceStatus.Scheduled, only.Status);
        Assert.Equal(plan.NextDueAt, only.DueAt);
        Assert.Equal("Ali Hassan", only.TechnicianName);
        Assert.Equal(2, only.ChecklistTotal);

        var listed = await faisal.GetAsync<PagedResult<PreventivePlanDto>>($"{Plans}?{new PreventivePlanFilter { BuildingCode = "B2", Take = 100 }.ToQuery()}");
        Assert.Contains(listed.Items, p => p.Id == plan.Id);

        using var invalid = await faisal.PostAsync(Plans, body with { Title = "  ", Interval = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("Title", (await invalid.ReadProblemAsync()).Errors.Keys);
    }

    [Fact]
    public async Task Technician_sees_seeded_visits_assigned_to_them_with_due_and_overdue_filters()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var mine = await ali.GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"{Occurrences}?{new PreventiveOccurrenceFilter { AssignedToMe = true, Open = true, Take = 50 }.ToQuery()}");
        Assert.NotEmpty(mine.Items);
        Assert.All(mine.Items, o => { Assert.Equal("Ali Hassan", o.TechnicianName); Assert.True(o.Status is PreventiveOccurrenceStatus.Scheduled or PreventiveOccurrenceStatus.InProgress); });
        var dues = mine.Items.Select(o => o.DueAt).ToList();
        Assert.Equal(dues.OrderBy(d => d).ToList(), dues);                       // soonest first

        var overdue = await ali.GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"{Occurrences}?{new PreventiveOccurrenceFilter { Overdue = true, Take = 50 }.ToQuery()}");
        Assert.NotEmpty(overdue.Items);
        Assert.All(overdue.Items, o => { Assert.True(o.IsOverdue); Assert.True(o.DueAt < DateTimeOffset.UtcNow); });

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var window = await ali.GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"{Occurrences}?{new PreventiveOccurrenceFilter { Open = true, DueFrom = today, DueTo = today.AddDays(7), Take = 50 }.ToQuery()}");
        Assert.All(window.Items, o => Assert.InRange(o.DueAt, new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), new DateTimeOffset(today.AddDays(8).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)));

        var history = await ali.GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"{Occurrences}?{new PreventiveOccurrenceFilter { Open = false, Status = PreventiveOccurrenceStatus.Completed, Take = 50 }.ToQuery()}");
        Assert.NotEmpty(history.Items);
        Assert.All(history.Items, o => Assert.Equal(PreventiveOccurrenceStatus.Completed, o.Status));
        Assert.All(history.Items.Where(o => !o.PlanTitle.StartsWith("Test plan")), o => Assert.Equal(o.ChecklistTotal, o.ChecklistDone));   // seeded history is fully ticked

        var seededPlans = await ali.GetAsync<PagedResult<PreventivePlanDto>>($"{Plans}?take=100");
        Assert.True(seededPlans.TotalCount >= 10);
        Assert.All(seededPlans.Items, p => Assert.NotNull(p.NextDueAt));
    }

    [Fact]
    public async Task Completing_a_visit_records_the_checklist_and_schedules_the_next_one()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var aliId = await TechnicianIdAsync(ali, TestUsers.Ali);
        var plan = await CreatePlanAsync(ali, "B1", aliId, PreventiveFrequency.Weekly);
        var first = Assert.Single((await OccurrencesOfAsync(ali, plan.Id)).Items);

        using var start = await ali.PostAsync($"{Occurrences}/{first.Id}/start", new { }, Guid.NewGuid().ToString());
        var started = await start.ReadAsync<PreventiveOccurrenceDto>();
        Assert.Equal(PreventiveOccurrenceStatus.InProgress, started.Status);
        Assert.NotNull(started.StartedAt);

        using var startAgain = await ali.PostAsync($"{Occurrences}/{first.Id}/start", new { });
        Assert.Equal(HttpStatusCode.Conflict, startAgain.StatusCode);

        var ticks = new List<PreventiveChecklistItemDto> { new("Clean filters", true), new("Check drain", false), new("Extra: replaced remote battery", true) };
        using var complete = await ali.PostAsync($"{Occurrences}/{first.Id}/complete", new CompletePreventiveOccurrenceRequest("Drain still slow", ticks), Guid.NewGuid().ToString());
        var done = await complete.ReadAsync<PreventiveOccurrenceDto>();
        Assert.Equal(PreventiveOccurrenceStatus.Completed, done.Status);
        Assert.Equal("Ali Hassan", done.CompletedBy);
        Assert.Equal("Drain still slow", done.Notes);
        Assert.Equal(3, done.Checklist.Count);
        Assert.True(done.Checklist.Single(c => c.Text == "Clean filters").Done);
        Assert.False(done.Checklist.Single(c => c.Text == "Check drain").Done);
        Assert.NotNull(done.NextDueAt);
        Assert.True(done.NextDueAt > DateTimeOffset.UtcNow);
        Assert.Equal(first.DueAt.AddDays(7), done.NextDueAt);

        var open = Assert.Single((await OccurrencesOfAsync(ali, plan.Id, open: true)).Items);
        Assert.Equal(PreventiveOccurrenceStatus.Scheduled, open.Status);
        Assert.Equal(done.NextDueAt, open.DueAt);
        Assert.Equal(0, open.ChecklistDone);
        Assert.Equal(2, open.ChecklistTotal);                                   // fresh copy of the template, not the ticked one

        var refreshed = await ali.GetAsync<PreventivePlanDto>($"{Plans}/{plan.Id}");
        Assert.Equal(open.DueAt, refreshed.NextDueAt);
        Assert.Equal(1, refreshed.CompletedOccurrences);

        using var completeClosed = await ali.PostAsync($"{Occurrences}/{first.Id}/complete", new CompletePreventiveOccurrenceRequest(null, null));
        Assert.Equal(HttpStatusCode.Conflict, completeClosed.StatusCode);
        Assert.Equal("Visit is closed", (await completeClosed.ReadProblemAsync()).Title);

        using var skip = await ali.PostAsync($"{Occurrences}/{open.Id}/skip", new SkipPreventiveOccurrenceRequest("Block closed"), Guid.NewGuid().ToString());
        var skipped = await skip.ReadAsync<PreventiveOccurrenceDto>();
        Assert.Equal(PreventiveOccurrenceStatus.Skipped, skipped.Status);
        Assert.Equal(open.DueAt.AddDays(7), skipped.NextDueAt);
        Assert.Equal(3, (await OccurrencesOfAsync(ali, plan.Id)).TotalCount);
    }

    [Fact]
    public async Task Raising_a_request_from_a_visit_creates_a_linked_corrective_request_once()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var aliId = await TechnicianIdAsync(ali, TestUsers.Ali);
        var plan = await CreatePlanAsync(ali, "B2", aliId);
        var visit = Assert.Single((await OccurrencesOfAsync(ali, plan.Id)).Items);

        using var raise = await ali.PostAsync($"{Occurrences}/{visit.Id}/raise-request",
            new RaiseRequestFromOccurrenceRequest(MaintenancePriority.High, "Compressor rattling, needs replacement", false, null, null, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, raise.StatusCode);
        var mr = await raise.ReadAsync<MaintenanceRequestDto>();
        Assert.StartsWith("MR-", mr.Number);
        Assert.Equal(MaintenanceCategory.HVAC, mr.Category);
        Assert.Equal(MaintenanceStatus.Assigned, mr.Status);
        Assert.Equal("Ali Hassan", mr.TechnicianName);
        Assert.Contains(mr.Timeline, e => e.Text.StartsWith("Raised from preventive visit"));

        var detail = await ali.GetAsync<PreventiveOccurrenceDto>($"{Occurrences}/{visit.Id}");
        Assert.Equal(mr.Id, detail.MaintenanceRequestId);
        Assert.Equal(mr.Number, detail.MaintenanceRequestNumber);

        var corrective = await ali.GetAsync<MaintenanceRequestDto>($"api/maintenance/{mr.Id}");
        Assert.Equal("B2", corrective.BuildingCode);

        using var again = await ali.PostAsync($"{Occurrences}/{visit.Id}/raise-request",
            new RaiseRequestFromOccurrenceRequest(MaintenancePriority.Low, "duplicate", false, null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("Request already raised", (await again.ReadProblemAsync()).Title);
    }

    [Fact]
    public async Task A_request_raised_from_a_visit_is_numbered_from_the_counter_not_after_the_highest_number()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);
        var aliId = await TechnicianIdAsync(ali, TestUsers.Ali);
        var plan = await CreatePlanAsync(ali, "B2", aliId);
        var visit = Assert.Single((await OccurrencesOfAsync(ali, plan.Id)).Items);

        // Ten numbers reserved and not yet written (an import in progress holds them): the next request must skip them.
        var prefix = $"MR-{DateTime.UtcNow.Year}-";
        int reserved;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Accommodation.Api.Data.AppDbContext>();
            reserved = await Accommodation.Api.Infrastructure.NumberSequences.NextAsync(db, prefix, 10,
                async c => Accommodation.Api.Infrastructure.NumberSequences.Tail(
                    await db.MaintenanceRequests.Where(r => r.Number.StartsWith(prefix)).MaxAsync(r => (string?)r.Number, c), prefix),
                CancellationToken.None);
        }

        using var raise = await ali.PostAsync($"{Occurrences}/{visit.Id}/raise-request",
            new RaiseRequestFromOccurrenceRequest(MaintenancePriority.Low, "Numbered after the reservation", false, null, null, null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, raise.StatusCode);
        Assert.Equal($"{prefix}{reserved + 10:0000}", (await raise.ReadAsync<MaintenanceRequestDto>()).Number);
    }

    [Fact]
    public async Task Building_scope_is_enforced_on_plans_and_occurrences()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var sami = await factory.AsAsync(TestUsers.Sami);                 // B1 only
        var samiId = Guid.Parse((await sami.GetAsync<UserProfileDto>("api/me")).Id);
        var b2 = await faisal.BuildingAsync("B2");
        var b2Plan = await CreatePlanAsync(faisal, "B2", await TechnicianIdAsync(faisal, TestUsers.Ali));
        var b2Visit = Assert.Single((await OccurrencesOfAsync(faisal, b2Plan.Id)).Items);

        using var create = await sami.PostAsync(Plans, new SavePreventivePlanRequest("Out of scope", null, MaintenanceCategory.Other, b2.Id, null, null,
            PreventiveFrequency.Monthly, 1, DateOnly.FromDateTime(DateTime.UtcNow), samiId, null, true), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal("Building outside your scope", (await create.ReadProblemAsync()).Title);

        using var listPlans = await sami.GetAsync($"{Plans}?buildingCode=B2");
        Assert.Equal(HttpStatusCode.Forbidden, listPlans.StatusCode);
        using var listVisits = await sami.GetAsync($"{Occurrences}?buildingCode=B2&open=true");
        Assert.Equal(HttpStatusCode.Forbidden, listVisits.StatusCode);

        var visible = await sami.GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"{Occurrences}?take=200");
        Assert.NotEmpty(visible.Items);
        Assert.All(visible.Items, o => Assert.Equal("B1", o.BuildingCode));
        Assert.DoesNotContain(visible.Items, o => o.Id == b2Visit.Id);

        using var detail = await sami.GetAsync($"{Occurrences}/{b2Visit.Id}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        using var plan = await sami.GetAsync($"{Plans}/{b2Plan.Id}");
        Assert.Equal(HttpStatusCode.NotFound, plan.StatusCode);

        using var start = await sami.PostAsync($"{Occurrences}/{b2Visit.Id}/start", new { });
        Assert.Equal(HttpStatusCode.Forbidden, start.StatusCode);
        using var update = await sami.PutAsJsonAsync($"{Plans}/{b2Plan.Id}", new SavePreventivePlanRequest("x", null, MaintenanceCategory.Other, b2.Id, null, null,
            PreventiveFrequency.Monthly, 1, DateOnly.FromDateTime(DateTime.UtcNow), null, null, true), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);

        using var noPermission = await (await factory.AsAsync(TestUsers.Noor)).DeleteAsync($"{Plans}/{b2Plan.Id}");
        Assert.Equal(HttpStatusCode.NoContent, noPermission.StatusCode);  // clerk holds Maintenance.Edit: deactivation allowed, history kept
        var deactivated = await faisal.GetAsync<PreventivePlanDto>($"{Plans}/{b2Plan.Id}");
        Assert.False(deactivated.IsActive);
        Assert.Null(deactivated.NextDueAt);
        Assert.Empty((await OccurrencesOfAsync(faisal, b2Plan.Id, open: true)).Items);
    }
}
