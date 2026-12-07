using System.Collections.Concurrent;
using System.Security.Cryptography;
using Accommodation.Web.Services.Api;
using Microsoft.Extensions.Options;

namespace Accommodation.Web.Services.Auth;

/// <summary>The API tokens of one browser session. Lives only in server memory, never in the cookie or the browser.</summary>
public sealed class TokenSession
{
    public required string AccessToken { get; set; }
    public required string RefreshToken { get; set; }
    public DateTimeOffset? AccessExpiresAt { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

/// <summary>
/// Server-side token store keyed by an opaque session id that travels in the authentication cookie as the
/// "sid" claim. Also hands out one-time tickets: the interactive login page cannot set cookies itself, so it
/// parks the tokens under a ticket and redirects to /auth/establish, which turns the ticket into a cookie.
/// </summary>
public sealed class TokenSessionStore(IOptions<WebSessionOptions> options, TimeProvider clock)
{
    public const string SessionClaim = "sid";

    private readonly ConcurrentDictionary<string, TokenSession> _sessions = new();
    private readonly ConcurrentDictionary<string, (TokenSession Session, DateTimeOffset ExpiresAt)> _tickets = new();
    private readonly TimeSpan _idle = TimeSpan.FromHours(Math.Max(1, options.Value.IdleHours));
    private DateTimeOffset _lastSweep;

    public string CreateTicket(TokenSession session)
    {
        Sweep();
        var ticket = NewId();
        _tickets[ticket] = (session, clock.GetUtcNow().AddMinutes(2));
        return ticket;
    }

    /// <summary>Consumes the ticket (one use) and returns the new session id, or null when it is unknown or expired.</summary>
    public string? Establish(string ticket)
    {
        if (!_tickets.TryRemove(ticket, out var parked) || parked.ExpiresAt < clock.GetUtcNow()) return null;
        var sid = NewId();
        parked.Session.LastSeen = clock.GetUtcNow();
        _sessions[sid] = parked.Session;
        return sid;
    }

    public TokenSession? Get(string? sid)
    {
        if (sid is null || !_sessions.TryGetValue(sid, out var s)) return null;
        var now = clock.GetUtcNow();
        if (now - s.LastSeen > _idle) { _sessions.TryRemove(sid, out _); return null; }
        s.LastSeen = now;
        return s;
    }

    public bool Exists(string? sid) => Get(sid) is not null;

    public TokenSession? Remove(string? sid) =>
        sid is not null && _sessions.TryRemove(sid, out var s) ? s : null;

    private void Sweep()
    {
        var now = clock.GetUtcNow();
        if (now - _lastSweep < TimeSpan.FromMinutes(5)) return;
        _lastSweep = now;
        foreach (var (key, value) in _tickets) if (value.ExpiresAt < now) _tickets.TryRemove(key, out _);
        foreach (var (key, value) in _sessions) if (now - value.LastSeen > _idle) _sessions.TryRemove(key, out _);
    }

    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}
