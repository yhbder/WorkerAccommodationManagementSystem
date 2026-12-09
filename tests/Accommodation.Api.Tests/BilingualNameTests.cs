using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Accommodation.Contracts;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Tests;

/// <summary>
/// Every name field is stored twice (English required, Arabic optional); the primary DTOs carry both and the related
/// names of other DTOs are resolved from the request's Accept-Language, falling back to the other language when one is
/// empty. These tests cover the behaviour that does not depend on the seed backfill of the migration.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BilingualNameTests(ApiFactory factory)
{
    private static string Suffix() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static void Speak(HttpClient http, string language)
    {
        http.DefaultRequestHeaders.AcceptLanguage.Clear();
        http.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue(language));
    }

    [Theory]
    [InlineData("Al Noor", "النور", false, "Al Noor")]
    [InlineData("Al Noor", "النور", true, "النور")]
    [InlineData("Al Noor", null, true, "Al Noor")]         // Arabic UI, no Arabic name: English
    [InlineData("Al Noor", "  ", true, "Al Noor")]         // blanks count as empty
    [InlineData(null, "النور", false, "النور")]            // English UI, English missing: Arabic
    [InlineData(null, null, true, "")]
    public void Display_name_prefers_the_ui_language_and_falls_back(string? en, string? ar, bool arabicUi, string expected)
    {
        Assert.Equal(expected, Bilingual.Display(en, ar, arabicUi));

        var dto = new LookupDto(Guid.Empty, "X", en ?? "", ar);
        var saved = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(arabicUi ? "ar-SA" : "en-US");
            Assert.Equal(expected, dto.DisplayName);
        }
        finally { CultureInfo.CurrentUICulture = saved; }
    }

    [Fact]
    public async Task Employer_and_worker_keep_both_names_and_related_names_follow_accept_language()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);        // Camp Manager: Workers.Edit, Contracts.Edit
        var suffix = Suffix();

        // Employer with both names; a second one with English only.
        using var created = await faisal.PostAsync("api/employers",
            new SaveEmployerRequest($"BL{suffix}", $"Bilingual Contracting {suffix}", NameAr: $"المقاولات الثنائية {suffix}"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var employer = await created.ReadAsync<EmployerDto>();
        Assert.Equal($"المقاولات الثنائية {suffix}", employer.NameAr);

        using var englishOnly = await faisal.PostAsync("api/employers",
            new SaveEmployerRequest($"EN{suffix}", $"English Only {suffix}", NameAr: "   "), Guid.NewGuid().ToString());
        var plain = await englishOnly.ReadAsync<EmployerDto>();
        Assert.Null(plain.NameAr);                                   // blanks are stored as null

        var listed = await faisal.GetAsync<List<EmployerDto>>("api/employers");
        Assert.Equal(employer.NameAr, listed.Single(e => e.Id == employer.Id).NameAr);

        // Worker with both names.
        var employee = $"BL{suffix}";
        using var workerResp = await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, employee, "Nadeem Akhtar", "Pakistani", "2987654321", null, null, FullNameAr: "نديم أختر"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, workerResp.StatusCode);
        var worker = await workerResp.ReadAsync<WorkerDto>();
        Assert.Equal("Nadeem Akhtar", worker.FullName);
        Assert.Equal("نديم أختر", worker.FullNameAr);
        Assert.Equal(employer.Name, worker.EmployerName);            // no Accept-Language: English

        // Search finds the worker by the Arabic name.
        var byArabic = await faisal.GetAsync<PagedResult<WorkerDto>>("api/workers?search=" + Uri.EscapeDataString("نديم"));
        Assert.Contains(byArabic.Items, w => w.Id == worker.Id);

        // Arabic UI: related names come back in Arabic, falling back to English where none was entered.
        Speak(faisal, "ar");
        var arabic = await faisal.GetAsync<WorkerDto>($"api/workers/{worker.Id}");
        Assert.Equal(employer.NameAr, arabic.EmployerName);
        Assert.Equal("نديم أختر", arabic.FullNameAr);
        Assert.Equal("Nadeem Akhtar", arabic.FullName);              // the primary DTO still carries both

        using var plainWorkerResp = await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(plain.Id, $"EN{suffix}", "Only English", null, "2987654322", null, null), Guid.NewGuid().ToString());
        var plainWorker = await plainWorkerResp.ReadAsync<WorkerDto>();
        Assert.Null(plainWorker.FullNameAr);
        Assert.Equal(plain.Name, plainWorker.EmployerName);          // fallback to English

        // Back to English: the same worker shows the English employer name.
        Speak(faisal, "en");
        var english = await faisal.GetAsync<WorkerDto>($"api/workers/{worker.Id}");
        Assert.Equal(employer.Name, english.EmployerName);

        // Update clears the Arabic name when it is sent empty.
        using var updated = await faisal.PutAsJsonAsync($"api/employers/{employer.Id}",
            new SaveEmployerRequest(employer.Code, employer.Name, NameAr: null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Null((await updated.ReadAsync<EmployerDto>()).NameAr);
    }

    [Fact]
    public async Task Estate_names_are_bilingual_and_site_name_on_a_building_follows_the_language()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var suffix = Suffix();

        var site = await (await faisal.PostAsync("api/estate/sites",
            new SaveSiteRequest($"S{suffix}", $"Bilingual site {suffix}", "Dammam", $"مجمع ثنائي {suffix}"), Guid.NewGuid().ToString())).ReadAsync<SiteDetailDto>();
        Assert.Equal($"مجمع ثنائي {suffix}", site.NameAr);

        var building = (await (await faisal.PostAsync("api/estate/buildings",
            new SaveBuildingRequest(site.Id, $"BL{suffix}", "Bilingual building", NameAr: "مبنى ثنائي"), Guid.NewGuid().ToString())).ReadAsync<EstateBuildingDto>()).Building;
        Assert.Equal("مبنى ثنائي", building.NameAr);
        Assert.Equal(site.Name, building.SiteName);

        var floor = await (await faisal.PostAsync($"api/estate/buildings/{building.Id}/floors",
            new SaveFloorRequest(0, "Ground floor", "الطابق الأرضي"), Guid.NewGuid().ToString())).ReadAsync<FloorDto>();
        Assert.Equal("الطابق الأرضي", floor.NameAr);

        var sites = await faisal.GetAsync<List<SiteDetailDto>>("api/estate/sites");
        Assert.Equal(site.NameAr, sites.Single(s => s.Id == site.Id).NameAr);

        Speak(faisal, "ar-SA");
        var buildings = await faisal.GetAsync<List<EstateBuildingDto>>($"api/estate/buildings?siteId={site.Id}");
        var mine = buildings.Single(b => b.Building.Id == building.Id).Building;
        Assert.Equal(site.NameAr, mine.SiteName);                    // related name resolved server-side
        Assert.Equal("مبنى ثنائي", mine.NameAr);
        Assert.Equal("Bilingual building", mine.Name);

        var snapshot = await faisal.SnapshotAsync(building.Id);
        Assert.Equal("الطابق الأرضي", snapshot.Floors.Single(f => f.Id == floor.Id).NameAr);
        Assert.Equal(site.NameAr, snapshot.Building.SiteName);
    }

    [Fact]
    public async Task Arabic_names_are_optional_but_bounded()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var admin = await factory.AsAsync(TestUsers.Admin);
        var suffix = Suffix();

        using var tooLong = await faisal.PostAsync("api/employers",
            new SaveEmployerRequest($"TL{suffix}", "Too long", NameAr: new string('ع', 201)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("NameAr", (await tooLong.ReadProblemAsync()).Errors.Keys);

        using var longFloor = await faisal.PostAsync($"api/estate/buildings/{(await faisal.BuildingAsync("B1")).Id}/floors",
            new SaveFloorRequest(97, "Too long", new string('ع', 101)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, longFloor.StatusCode);

        // Roles: Arabic optional, kept on read.
        var roleName = $"Bilingual role {suffix}";
        using var role = await admin.PostAsync("api/admin/roles",
            new SaveRoleRequest(roleName, "Reads dashboards", ["Dashboard.View"], "دور ثنائي"), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, role.StatusCode);
        var roles = await admin.GetAsync<List<RoleDto>>("api/admin/roles");
        Assert.Equal("دور ثنائي", roles.Single(r => r.Name == roleName).NameAr);
    }
}
