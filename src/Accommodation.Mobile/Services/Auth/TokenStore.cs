namespace Accommodation.Mobile.Services.Auth;

public interface ITokenStore
{
    Task<string?> GetAccessTokenAsync();
    Task<string?> GetRefreshTokenAsync();
    Task SetAsync(string access, string refresh);
    void Clear();
}

/// <summary>Tokens live in the OS keychain / Android KeyStore. Never Preferences or localStorage.</summary>
public sealed class SecureTokenStore(ISecureStorage storage) : ITokenStore
{
    private const string AccessKey = "auth_access";
    private const string RefreshKey = "auth_refresh";

    public Task<string?> GetAccessTokenAsync() => storage.GetAsync(AccessKey);
    public Task<string?> GetRefreshTokenAsync() => storage.GetAsync(RefreshKey);

    public async Task SetAsync(string access, string refresh)
    {
        await storage.SetAsync(AccessKey, access);
        await storage.SetAsync(RefreshKey, refresh);
    }

    public void Clear()
    {
        storage.Remove(AccessKey);
        storage.Remove(RefreshKey);
    }
}

/// <summary>
/// Singleton that owns "who is signed in" for the whole app. The scoped
/// AuthenticationStateProvider, the HTTP handler and the account service all talk to this,
/// so there is exactly one place that updates storage and raises the change event.
/// </summary>
public sealed class AuthSession(ITokenStore tokens)
{
    public event Action? Changed;

    public async Task<string?> GetAccessTokenAsync()
    {
        try { return await tokens.GetAccessTokenAsync(); }
        catch { tokens.Clear(); return null; }      // KeyStore reset on some Android devices
    }

    public Task<string?> GetRefreshTokenAsync() => tokens.GetRefreshTokenAsync();

    /// <summary>Called after login/MFA: persists tokens and publishes the new state.</summary>
    public async Task SignInAsync(string access, string refresh)
    {
        await tokens.SetAsync(access, refresh);
        Changed?.Invoke();
    }

    /// <summary>Called by the refresh flow: new tokens, same user, no UI churn.</summary>
    public Task ReplaceTokensAsync(string access, string refresh) => tokens.SetAsync(access, refresh);

    public void SignOut()
    {
        tokens.Clear();
        Changed?.Invoke();
    }
}
