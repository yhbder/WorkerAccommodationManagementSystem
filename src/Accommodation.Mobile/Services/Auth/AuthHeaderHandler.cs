using System.Net;
using System.Net.Http.Headers;
using Accommodation.Contracts.Auth;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Auth;

/// <summary>
/// Attaches the bearer token to every API call and, on 401, refreshes once and retries.
/// A failed refresh signs the user out (the router then bounces to /login).
/// </summary>
public sealed class AuthHeaderHandler(AuthSession session, IHttpClientFactory http) : DelegatingHandler
{
    private static readonly SemaphoreSlim RefreshLock = new(1, 1);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // The API resolves related names (employer, building, technician…) for the app language.
        request.Headers.AcceptLanguage.Clear();
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName));
        var access = await session.GetAccessTokenAsync();
        if (!string.IsNullOrEmpty(access))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);

        var response = await base.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized) return response;

        if (!await TryRefreshAsync(access, ct))
        {
            session.SignOut();
            return response;
        }

        response.Dispose();
        var retry = await CloneAsync(request);
        retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await session.GetAccessTokenAsync());
        return await base.SendAsync(retry, ct);
    }

    private async Task<bool> TryRefreshAsync(string? accessUsed, CancellationToken ct)
    {
        await RefreshLock.WaitAsync(ct);
        try
        {
            // Another request may have refreshed while we waited.
            var current = await session.GetAccessTokenAsync();
            if (!string.IsNullOrEmpty(current) && current != accessUsed) return true;

            var refresh = await session.GetRefreshTokenAsync();
            if (string.IsNullOrEmpty(refresh)) return false;

            using var resp = await http.CreateClient(ApiAccountService.AuthClientName)
                .PostAsJsonAsync("api/auth/refresh", new RefreshRequest(refresh), ApiJson.Options, ct);
            if (!resp.IsSuccessStatusCode) return false;

            var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options, ct);
            if (body?.AccessToken is null || body.RefreshToken is null) return false;

            await session.ReplaceTokensAsync(body.AccessToken, body.RefreshToken);
            return true;
        }
        catch (HttpRequestException) { return false; }
        finally { RefreshLock.Release(); }
    }

    private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage req)
    {
        var clone = new HttpRequestMessage(req.Method, req.RequestUri) { Version = req.Version };
        if (req.Content is not null)
        {
            var bytes = await req.Content.ReadAsByteArrayAsync();
            clone.Content = new ByteArrayContent(bytes);
            foreach (var h in req.Content.Headers) clone.Content.Headers.TryAddWithoutValidation(h.Key, h.Value);
        }
        foreach (var h in req.Headers)
            if (h.Key != "Authorization") clone.Headers.TryAddWithoutValidation(h.Key, h.Value);
        foreach (var o in req.Options) clone.Options.TryAdd(o.Key, o.Value);
        return clone;
    }
}
