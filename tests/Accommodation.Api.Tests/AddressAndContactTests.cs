using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Workers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>
/// The address card and employer contacts: a building and an employer carry a Google-style address plus a separate
/// Saudi Short Address, both validated; an employer has several contacts of which exactly one is primary, and the
/// legacy ContactName/Phone/Email columns (reports, contract-expiry e-mails) follow that primary contact.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AddressAndContactTests(ApiFactory factory)
{
    private static string Suffix() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static readonly AddressDto Dammam = new("King Fahd Rd, Dammam 32241, Saudi Arabia", "RRRD2929", 26.4207, 50.0888, "ChIJtest-dammam");

    private static async Task<EmployerDto> CreateEmployerAsync(HttpClient http, SaveEmployerRequest request)
    {
        using var resp = await http.PostAsync("api/employers", request, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return await resp.ReadAsync<EmployerDto>();
    }

    private static async Task<EmployerDto> UpdateEmployerAsync(HttpClient http, Guid id, SaveEmployerRequest request)
    {
        using var resp = await http.PutAsJsonAsync($"api/employers/{id}", request, ApiTestClient.Json);
        return await resp.ReadAsync<EmployerDto>();
    }

    private static async Task<HttpValidationProblemDetails> UpdateEmployerProblemAsync(HttpClient http, Guid id, SaveEmployerRequest request)
    {
        using var resp = await http.PutAsJsonAsync($"api/employers/{id}", request, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        return await resp.ReadProblemAsync();
    }

    [Fact]
    public async Task Building_address_is_saved_read_back_and_kept_when_omitted()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var suffix = Suffix();
        var site = await (await faisal.PostAsync("api/estate/sites", new SaveSiteRequest($"AS{suffix}", "Address test site", "Dammam"), Guid.NewGuid().ToString())).ReadAsync<SiteDetailDto>();

        using var created = await faisal.PostAsync("api/estate/buildings", new SaveBuildingRequest(site.Id, $"AB{suffix}", "Address test building", Address: Dammam), Guid.NewGuid().ToString());
        var building = (await created.ReadAsync<EstateBuildingDto>()).Building;
        Assert.Equal(Dammam, building.Address);
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=26.4207,50.0888", building.Address!.MapsUrl);

        // Both building lists project the address (estate setup and the inventory list the mobile app uses).
        Assert.Equal(Dammam, (await faisal.GetAsync<List<EstateBuildingDto>>("api/estate/buildings")).Single(b => b.Building.Id == building.Id).Building.Address);
        Assert.Equal(Dammam, (await faisal.BuildingAsync($"AB{suffix}")).Address);

        // A request without an address (older client) keeps it; the Short Address is upper-cased and stored on its own.
        using var renamed = await faisal.PutAsJsonAsync($"api/estate/buildings/{building.Id}", new SaveBuildingRequest(site.Id, $"AB{suffix}", "Renamed building"), ApiTestClient.Json);
        Assert.Equal(Dammam, (await renamed.ReadAsync<EstateBuildingDto>()).Building.Address);
        using var shortOnly = await faisal.PutAsJsonAsync($"api/estate/buildings/{building.Id}", new SaveBuildingRequest(site.Id, $"AB{suffix}", "Renamed building", Address: new AddressDto(ShortAddress: "abcd1234")), ApiTestClient.Json);
        var after = (await shortOnly.ReadAsync<EstateBuildingDto>()).Building.Address!;
        Assert.Equal("ABCD1234", after.ShortAddress);
        Assert.Null(after.Line);
        Assert.False(after.HasCoordinates);

        // An empty address clears it.
        using var cleared = await faisal.PutAsJsonAsync($"api/estate/buildings/{building.Id}", new SaveBuildingRequest(site.Id, $"AB{suffix}", "Renamed building", Address: AddressDto.Empty), ApiTestClient.Json);
        Assert.True((await cleared.ReadAsync<EstateBuildingDto>()).Building.Address!.IsEmpty);

        // Remove the empty building again so the demo estate's building list (asserted elsewhere) stays B1 and B2.
        var admin = await factory.AsAsync(TestUsers.Admin);
        using var deleted = await admin.DeleteAsync($"api/estate/buildings/{building.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Short_address_and_coordinates_are_validated()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var siteId = (await faisal.GetAsync<List<SiteDetailDto>>("api/estate/sites"))[0].Id;

        async Task<string> RejectedAsync(AddressDto address)
        {
            using var resp = await faisal.PostAsync("api/estate/buildings", new SaveBuildingRequest(siteId, $"AV{Suffix()}", "Invalid address", Address: address), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            return (await resp.ReadProblemAsync()).Errors.Keys.Single();
        }

        Assert.Equal("Address.ShortAddress", await RejectedAsync(new AddressDto(ShortAddress: "RRR2929")));      // 3 letters
        Assert.Equal("Address.ShortAddress", await RejectedAsync(new AddressDto(ShortAddress: "RRRD29291")));    // too long
        Assert.Equal("Address.ShortAddress", await RejectedAsync(new AddressDto(ShortAddress: "2929RRRD")));     // digits first
        Assert.Equal("Address.Latitude", await RejectedAsync(new AddressDto(Latitude: 95, Longitude: 50)));
        Assert.Equal("Address.Longitude", await RejectedAsync(new AddressDto(Latitude: 26, Longitude: 181)));
        Assert.Equal("Address.Latitude", await RejectedAsync(new AddressDto(Latitude: 26)));                      // half a pin
        Assert.Equal("Address.Line", await RejectedAsync(new AddressDto(Line: new string('x', 501))));

        Assert.True(AddressRules.IsValidShortAddress("rrrd2929"));
        Assert.False(AddressRules.IsValidShortAddress("RRRD 2929"));
        Assert.True(AddressRules.IsValidShortAddress(null));
    }

    [Fact]
    public async Task Employer_address_and_contacts_are_saved_with_the_legacy_columns_following_the_primary()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var code = $"AC{Suffix()}";
        var contacts = new List<SaveEmployerContactRequest>
        {
            new(null, "Hassan Ali", "Camp liaison", "+966 50 123 4567", "hassan@contacts.example", new AddressDto("Office 12, Al Khobar", "KHBR1234", 26.28, 50.21), IsPrimary: true),
            new(null, "Sara Noor", "Accountant", "0551234567", "sara@contacts.example")
        };
        var employer = await CreateEmployerAsync(admin, new SaveEmployerRequest(code, "Contacts & Address Ltd", "ignored", "ignored", "ignored@example", Dammam, contacts));

        Assert.Equal(Dammam, employer.Address);
        Assert.Equal(2, employer.Contacts!.Count);
        var primary = Assert.Single(employer.Contacts, c => c.IsPrimary);
        Assert.Equal("Hassan Ali", primary.FullName);
        Assert.Equal("+966 50 123 4567", primary.Mobile);                       // stored as typed
        Assert.Equal("KHBR1234", primary.Address.ShortAddress);
        Assert.Equal(primary, employer.PrimaryContact);
        Assert.Equal(primary.Id, employer.Contacts[0].Id);                      // primary first
        // Legacy columns mirror the primary contact, not the three values sent in the request.
        Assert.Equal("Hassan Ali", employer.ContactName);
        Assert.Equal("+966 50 123 4567", employer.ContactPhone);
        Assert.Equal("hassan@contacts.example", employer.ContactEmail);

        var listed = (await admin.GetAsync<List<EmployerDto>>("api/employers")).Single(e => e.Code == code);
        Assert.Equal(employer with { Contacts = null }, listed with { Contacts = null });
        Assert.Equal(employer.Contacts, listed.Contacts!);

        // The audit trail covers the new entity and folds the owned address into the employer's row.
        var audit = await admin.GetAsync<PagedResult<AuditEntryDto>>("api/admin/audit?entityType=EmployerContact&action=Created&take=50");
        Assert.Contains(audit.Items, a => a.EntityId == primary.Id.ToString() && a.Changes!.Contains("Hassan Ali") && a.Changes.Contains("KHBR1234"));
        var employerAudit = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?entityType=Employer&entityId={employer.Id}&take=50");
        Assert.Contains(employerAudit.Items, a => a.Changes!.Contains("address.shortAddress") && a.Changes.Contains("RRRD2929"));
    }

    [Fact]
    public async Task Switching_primary_clears_the_previous_one_and_exactly_one_primary_is_enforced()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var code = $"AP{Suffix()}";
        var employer = await CreateEmployerAsync(admin, new SaveEmployerRequest(code, "Primary Switch Co.", Contacts:
        [
            new(null, "First Person", Mobile: "0501111111", Email: "first@contacts.example", IsPrimary: true),
            new(null, "Second Person", Mobile: "0502222222", Email: "second@contacts.example")
        ]));
        var first = employer.Contacts!.Single(c => c.FullName == "First Person");
        var second = employer.Contacts!.Single(c => c.FullName == "Second Person");
        Assert.True(first.IsPrimary);

        // Make the second primary: the first is cleared automatically and the legacy columns move with it.
        var switched = await UpdateEmployerAsync(admin, employer.Id, new SaveEmployerRequest(code, "Primary Switch Co.", Contacts:
        [
            new(first.Id, "First Person", Mobile: "0501111111", Email: "first@contacts.example"),
            new(second.Id, "Second Person", Mobile: "0502222222", Email: "second@contacts.example", IsPrimary: true)
        ]));
        Assert.False(switched.Contacts!.Single(c => c.Id == first.Id).IsPrimary);
        Assert.True(switched.Contacts.Single(c => c.Id == second.Id).IsPrimary);
        Assert.Equal("Second Person", switched.ContactName);
        Assert.Equal("0502222222", switched.ContactPhone);
        Assert.Equal("second@contacts.example", switched.ContactEmail);

        // Two primaries are refused; none flagged makes the first one primary.
        var problem = await UpdateEmployerProblemAsync(admin, employer.Id, new SaveEmployerRequest(code, "Primary Switch Co.", Contacts:
        [
            new(first.Id, "First Person", IsPrimary: true),
            new(second.Id, "Second Person", IsPrimary: true)
        ]));
        Assert.Contains("Only one contact", problem.Errors["Contacts"][0]);

        var none = await UpdateEmployerAsync(admin, employer.Id, new SaveEmployerRequest(code, "Primary Switch Co.", Contacts:
        [
            new(second.Id, "Second Person", Mobile: "0502222222"),
            new(first.Id, "First Person", Mobile: "0501111111")
        ]));
        Assert.True(none.Contacts!.Single(c => c.Id == second.Id).IsPrimary);
        Assert.Equal("Second Person", none.ContactName);

        // The database agrees: one primary row per employer.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Accommodation.Api.Data.AppDbContext>();
        Assert.Equal(1, await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.EmployerContacts, c => c.EmployerId == employer.Id && c.IsPrimary));
    }

    [Fact]
    public async Task Contacts_are_updated_removed_and_left_alone_when_the_request_has_none()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var code = $"AU{Suffix()}";
        var employer = await CreateEmployerAsync(admin, new SaveEmployerRequest(code, "Contact Updates Co.", Contacts:
        [
            new(null, "Keep Me", Mobile: "0503333333", IsPrimary: true),
            new(null, "Drop Me", Mobile: "0504444444"),
            new(null, "Rename Me", Mobile: "0505555555")
        ]));
        var keep = employer.Contacts!.Single(c => c.FullName == "Keep Me");
        var rename = employer.Contacts!.Single(c => c.FullName == "Rename Me");

        // Contacts null: the employer is renamed, the contacts and the legacy columns stay.
        var renamedEmployer = await UpdateEmployerAsync(admin, employer.Id, new SaveEmployerRequest(code, "Contact Updates Ltd", "someone else", "0500000000", "else@example.com"));
        Assert.Equal(3, renamedEmployer.Contacts!.Count);
        Assert.Equal("Keep Me", renamedEmployer.ContactName);
        Assert.Equal("0503333333", renamedEmployer.ContactPhone);

        // A list: one dropped, one renamed with an address, one added.
        var updated = await UpdateEmployerAsync(admin, employer.Id, new SaveEmployerRequest(code, "Contact Updates Ltd", Contacts:
        [
            new(keep.Id, "Keep Me", "Site manager", "0503333333", "keep@contacts.example", IsPrimary: true),
            new(rename.Id, "Renamed Person", Address: new AddressDto(ShortAddress: "rrrd2929")),
            new(null, "New Person", Mobile: "0506666666")
        ]));
        Assert.Equal(3, updated.Contacts!.Count);
        Assert.DoesNotContain(updated.Contacts, c => c.FullName == "Drop Me");
        Assert.Equal("RRRD2929", updated.Contacts.Single(c => c.Id == rename.Id).Address.ShortAddress);
        Assert.Equal("Renamed Person", updated.Contacts.Single(c => c.Id == rename.Id).FullName);
        Assert.Contains(updated.Contacts, c => c.FullName == "New Person" && c.Id != Guid.Empty);
        Assert.Equal("Site manager", updated.PrimaryContact!.JobTitle);
        Assert.Equal("keep@contacts.example", updated.ContactEmail);

        // A contact of another employer cannot be claimed.
        var other = await CreateEmployerAsync(admin, new SaveEmployerRequest($"AO{Suffix()}", "Other Co.", Contacts: [new(null, "Theirs")]));
        var problem = await UpdateEmployerProblemAsync(admin, employer.Id, new SaveEmployerRequest(code, "Contact Updates Ltd", Contacts: [new(other.Contacts![0].Id, "Theirs")]));
        Assert.Contains("do not belong", problem.Errors["Contacts"][0]);

        // An empty list removes every contact; the legacy columns then come from the request again.
        var emptied = await UpdateEmployerAsync(admin, employer.Id, new SaveEmployerRequest(code, "Contact Updates Ltd", "Fallback Name", "0507777777", "fallback@example.com", Contacts: []));
        Assert.Empty(emptied.Contacts!);
        Assert.Equal("Fallback Name", emptied.ContactName);
        Assert.Equal("0507777777", emptied.ContactPhone);
    }

    [Fact]
    public async Task Contact_fields_are_validated_and_saudi_mobile_forms_are_accepted()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var code = $"AW{Suffix()}";
        var employer = await CreateEmployerAsync(admin, new SaveEmployerRequest(code, "Validation Co."));

        async Task<(string Field, string Message)> RejectedAsync(SaveEmployerContactRequest contact)
        {
            var problem = await UpdateEmployerProblemAsync(admin, employer.Id, new SaveEmployerRequest(code, "Validation Co.", Contacts: [contact]));
            var (field, messages) = problem.Errors.Single();
            return (field, messages[0]);
        }

        Assert.Equal("Contacts[0].FullName", (await RejectedAsync(new(null, "  "))).Field);
        Assert.Equal("Contacts[0].Mobile", (await RejectedAsync(new(null, "Bad Mobile", Mobile: "12345"))).Field);
        Assert.Equal("Contacts[0].Mobile", (await RejectedAsync(new(null, "Bad Mobile", Mobile: "0401234567"))).Field);      // not a 05 number
        Assert.Equal("Contacts[0].Email", (await RejectedAsync(new(null, "Bad Mail", Email: "not-an-address"))).Field);
        Assert.Equal("Contacts[0].Address.ShortAddress", (await RejectedAsync(new(null, "Bad Short", Address: new AddressDto(ShortAddress: "RR2929")))).Field);
        Assert.Equal("Contacts[0].Address.Latitude", (await RejectedAsync(new(null, "Bad Pin", Address: new AddressDto(Latitude: 91, Longitude: 50)))).Field);
        Assert.Equal("Contacts[0].JobTitle", (await RejectedAsync(new(null, "Long Title", JobTitle: new string('t', 101)))).Field);

        foreach (var mobile in new[] { "0501234567", "050 123 4567", "+966501234567", "+966 50 123 4567", "00966501234567", "501234567", "+971501234567" })
        {
            var saved = await UpdateEmployerAsync(admin, employer.Id, new SaveEmployerRequest(code, "Validation Co.", Contacts: [new(null, "Mobile Form", Mobile: mobile)]));
            Assert.Equal(mobile, saved.Contacts!.Single().Mobile);
            Assert.Equal(mobile, saved.ContactPhone);
        }

        // Permissions: the employer routes need Contracts.Edit (Faisal has it, the technician does not).
        var ali = await factory.AsAsync(TestUsers.Ali);
        using var forbidden = await ali.PutAsJsonAsync($"api/employers/{employer.Id}", new SaveEmployerRequest(code, "Validation Co."), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }
}
