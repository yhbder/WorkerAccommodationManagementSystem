using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Dashboard;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Settings;
using Accommodation.Contracts.Workers;

namespace Accommodation.Api.Tests;

/// <summary>
/// One window for "nearing expiry" everywhere: the dashboard tile and the contracts list's expiring-only filter
/// follow Settings › Contract expiry warning (days), like the contract state badge and the notification sweep.
/// Found by the UAT runbook, which had to warn testers that the tile and the switch were fixed at 60 days.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ContractExpiryWindowTests(ApiFactory factory)
{
    [Fact]
    public async Task Dashboard_tile_and_expiring_only_filter_follow_the_configured_window()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var before = await admin.GetAsync<SystemSettingsDto>("api/settings");
        async Task SetWindowAsync(int days)
        {
            using var resp = await admin.PutAsJsonAsync("api/settings", new SaveSystemSettingsRequest(before.ApproveReservations, before.ApproveCheckIns, before.ApproveTransfers,
                before.ApproveCheckOuts, before.ApproveMoveOuts, before.ReservationExpiryHours, before.OverContractPolicy, days, before.AccessControlMode, before.AccessControlBaseUrl, before.NationalIdExpiryWarningDays), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // An employer whose only contract ends in 20 days.
        var code = $"EW{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        var employer = await (await admin.PostAsync("api/employers", new SaveEmployerRequest(code, $"Expiry {code} Co."), Guid.NewGuid().ToString())).ReadAsync<EmployerDto>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using (var contract = await admin.PostAsync("api/contracts", new SaveContractRequest(employer.Id, $"CT-{code}", today.AddDays(-30), today.AddDays(20), 5, null, null, true), Guid.NewGuid().ToString()))
            Assert.Equal(HttpStatusCode.Created, contract.StatusCode);

        try
        {
            await SetWindowAsync(10);   // 20 days away is outside a 10-day window
            var dash = await admin.GetAsync<DashboardSummaryDto>("api/dashboard/summary");
            Assert.Equal(10, dash.ContractExpiryWarningDays);
            var narrow = await admin.GetAsync<PagedResult<ContractDto>>($"api/contracts?employerId={employer.Id}&expiringOnly=true");
            Assert.Empty(narrow.Items);
            var narrowCount = dash.ContractsNearingExpiry;

            await SetWindowAsync(30);   // and inside a 30-day window
            dash = await admin.GetAsync<DashboardSummaryDto>("api/dashboard/summary");
            Assert.Equal(30, dash.ContractExpiryWarningDays);
            Assert.True(dash.ContractsNearingExpiry > narrowCount, $"tile went from {narrowCount} to {dash.ContractsNearingExpiry}");
            var wide = await admin.GetAsync<PagedResult<ContractDto>>($"api/contracts?employerId={employer.Id}&expiringOnly=true");
            Assert.Single(wide.Items);
            Assert.Equal(ContractState.Expiring, wide.Items[0].State);
        }
        finally { await SetWindowAsync(before.ContractExpiryWarningDays); }
    }
}
