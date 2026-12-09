using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Data;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>
/// Setup › Localization: every text of the apps lives in LocalizationResources, seeded from the embedded resx files,
/// served anonymously as one bundle with an ETag, searchable and editable by Setup holders, and put back to the
/// shipped wording on request. An edit survives the next seeding; an untouched row follows the shipped text.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LocalizationTests(ApiFactory factory)
{
    [Fact]
    public async Task Bundle_is_anonymous_seeded_from_the_resx_files_and_answers_304_to_its_etag()
    {
        var anonymous = factory.CreateClient();
        using var resp = await anonymous.GetAsync("api/localization");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var etag = resp.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrEmpty(etag));
        var bundle = (await resp.Content.ReadFromJsonAsync<LocalizationBundleDto>(ApiTestClient.Json))!;
        Assert.Equal(etag, $"\"{bundle.Version}\"");
        Assert.True(bundle.Items.Count > 1000, $"only {bundle.Items.Count} texts");

        var setup = Assert.Single(bundle.Items, x => x.Key == "Setup");                 // office resx, both languages
        Assert.Equal("Setup", setup.En);
        Assert.Equal("الإعداد", setup.Ar);
        Assert.Equal("Beds", Assert.Single(bundle.Items, x => x.Key == "Beds").En);     // office wording wins the shared key
        Assert.Equal("beds", Assert.Single(bundle.Items, x => x.Key == "Mobile:Beds").En);   // the field app keeps its own
        Assert.Contains(bundle.Items, x => x.Key == "Validation.Required");

        using var again = new HttpRequestMessage(HttpMethod.Get, "api/localization");
        again.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var notModified = await anonymous.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
    }

    [Fact]
    public async Task Search_needs_setup_view_and_finds_texts_by_key_english_or_arabic()
    {
        var ali = await factory.AsAsync(TestUsers.Ali);                               // technician: no Setup permission
        using var forbidden = await ali.GetAsync("api/setup/localization?search=Setup");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var byArabic = await faisal.GetAsync<PagedResult<LocalizationResourceDto>>("api/setup/localization?search=" + Uri.EscapeDataString("الإعداد"));
        Assert.Contains(byArabic.Items, x => x.Key == "Setup");
        var byKey = await faisal.GetAsync<PagedResult<LocalizationResourceDto>>("api/setup/localization?search=SetupHint.&take=5");
        Assert.True(byKey.TotalCount >= 7);
        Assert.Equal(5, byKey.Items.Count);
        Assert.All(byKey.Items, x => Assert.StartsWith("SetupHint.", x.Key));
        var missing = await faisal.GetAsync<PagedResult<LocalizationResourceDto>>("api/setup/localization?missingArabic=true&take=200");
        Assert.All(missing.Items, x => Assert.True(string.IsNullOrEmpty(x.Arabic)));
    }

    [Fact]
    public async Task Editing_a_text_updates_the_bundle_keeps_placeholders_and_can_be_reset()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var ali = await factory.AsAsync(TestUsers.Ali);
        var anonymous = factory.CreateClient();
        const string key = "DeleteItemConfirm";                                            // "Delete {0} ({1})? …"
        var before = (await faisal.GetAsync<PagedResult<LocalizationResourceDto>>($"api/setup/localization?search={key}")).Items.Single(x => x.Key == key);
        Assert.False(before.IsCustomized);
        var oldEtag = (await anonymous.GetAsync("api/localization")).Headers.ETag!.Tag;

        using var noPermission = await ali.PutAsJsonAsync($"api/setup/localization/{key}", new SaveLocalizationRequest("Remove {0} ({1})?", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Forbidden, noPermission.StatusCode);
        using var lostPlaceholder = await faisal.PutAsJsonAsync($"api/setup/localization/{key}", new SaveLocalizationRequest("Remove {0}?", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, lostPlaceholder.StatusCode);
        Assert.Contains("{1}", (await lostPlaceholder.ReadProblemAsync()).Errors["English"][0]);
        using var arabicLostIt = await faisal.PutAsJsonAsync($"api/setup/localization/{key}", new SaveLocalizationRequest("Remove {0} ({1})?", "حذف {0}؟"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, arabicLostIt.StatusCode);
        Assert.True((await arabicLostIt.ReadProblemAsync()).Errors.ContainsKey("Arabic"));
        using var empty = await faisal.PutAsJsonAsync($"api/setup/localization/{key}", new SaveLocalizationRequest(" ", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using var unknown = await faisal.PutAsJsonAsync("api/setup/localization/NoSuchKey", new SaveLocalizationRequest("x", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        using var saved = await faisal.PutAsJsonAsync($"api/setup/localization/{key}", new SaveLocalizationRequest("Remove {0} ({1}) for good?", "إزالة {0} ({1}) نهائيًا؟"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var edited = await saved.ReadAsync<LocalizationResourceDto>();
        Assert.True(edited.IsCustomized);
        Assert.Equal(before.DefaultEnglish, edited.DefaultEnglish);

        using var bundleResp = await anonymous.GetAsync("api/localization");
        Assert.NotEqual(oldEtag, bundleResp.Headers.ETag!.Tag);
        var entry = (await bundleResp.Content.ReadFromJsonAsync<LocalizationBundleDto>(ApiTestClient.Json))!.Items.Single(x => x.Key == key);
        Assert.Equal("Remove {0} ({1}) for good?", entry.En);
        Assert.Equal("إزالة {0} ({1}) نهائيًا؟", entry.Ar);

        using var reset = await faisal.PostAsync($"api/setup/localization/{key}/reset", null);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        var restored = await reset.ReadAsync<LocalizationResourceDto>();
        Assert.False(restored.IsCustomized);
        Assert.Equal(before.English, restored.English);
        Assert.Equal(before.Arabic, restored.Arabic);
    }

    [Fact]
    public async Task Seeding_again_keeps_edited_texts_and_refreshes_untouched_ones()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        const string edited = "ItemSaved", untouched = "ItemDeleted";
        using var save = await faisal.PutAsJsonAsync($"api/setup/localization/{edited}", new SaveLocalizationRequest("Saved, well done", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.LocalizationResources.SingleAsync(x => x.Key == untouched);
            row.English = "stale wording"; row.DefaultEnglish = "stale wording";        // as if an older release had seeded it
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<LocalizationSeeder>().SeedAsync();
        }

        var rows = (await faisal.GetAsync<PagedResult<LocalizationResourceDto>>("api/setup/localization?search=Item&take=200")).Items;
        var kept = rows.Single(x => x.Key == edited);
        Assert.True(kept.IsCustomized);
        Assert.Equal("Saved, well done", kept.English);
        var refreshed = rows.Single(x => x.Key == untouched);
        Assert.False(refreshed.IsCustomized);
        Assert.Equal("Item deleted", refreshed.English);
        Assert.Equal("Item deleted", refreshed.DefaultEnglish);

        using var undo = await faisal.PostAsync($"api/setup/localization/{edited}/reset", null);
        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
    }
}
