using System.Net;
using System.Net.Http.Headers;

namespace Accommodation.Web.Services.Auth;

/// <summary>
/// Adds the session's bearer token to every API call and, on 401, refreshes once and retries.
/// Scoped per circuit (so it sees the circuit's session); the pooled primary handler comes from
/// IHttpMessageHandlerFactory. A failed refresh leaves the 401 to the caller, whose page bounces to /login.
/// </summary>
public sealed class BearerTokenHandler(UserSession session, TokenRefresher refresher) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // The API resolves related names (employer, building, technician…) for this language.
        request.Headers.AcceptLanguage.Clear();
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName));
        var access = await session.GetAccessTokenAsync();
        if (!string.IsNullOrEmpty(access))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);

        var response = await base.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized || access is null) return response;

        var sid = await session.GetSessionIdAsync();
        var fresh = sid is null ? null : await refresher.RefreshAsync(sid, access, ct);
        if (fresh is null) return response;

        response.Dispose();
        var retry = await CloneAsync(request);
        retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fresh);
        return await base.SendAsync(retry, ct);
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
