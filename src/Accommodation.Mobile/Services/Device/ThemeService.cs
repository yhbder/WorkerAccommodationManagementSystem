using Microsoft.JSInterop;

namespace Accommodation.Mobile.Services.Device;

/// <summary>Bootstrap 5.3 dark mode = data-bs-theme on html. Follows the OS unless the user overrides.</summary>
public sealed class ThemeService(IJSRuntime js, IPreferences prefs) : IDisposable
{
    private bool _subscribed;

    public string Choice => prefs.Get(AppConfig.PrefThemeChoice, "system");   // system | light | dark

    public async Task ApplyAsync(string? choice = null)
    {
        if (choice is not null) prefs.Set(AppConfig.PrefThemeChoice, choice);
        choice ??= Choice;

        var effective = choice == "system"
            ? (Application.Current?.RequestedTheme == AppTheme.Dark ? "dark" : "light")
            : choice;

        try { await js.InvokeVoidAsync("app.setTheme", effective); } catch { }

        if (!_subscribed && Application.Current is not null)
        {
            Application.Current.RequestedThemeChanged += OnSystemThemeChanged;
            _subscribed = true;
        }
    }

    private void OnSystemThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        if (Choice == "system") _ = ApplyAsync();
    }

    public void Dispose()
    {
        if (_subscribed && Application.Current is not null)
            Application.Current.RequestedThemeChanged -= OnSystemThemeChanged;
    }
}
