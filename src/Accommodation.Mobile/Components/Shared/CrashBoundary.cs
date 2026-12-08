using Accommodation.Mobile.Services.Device;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Accommodation.Mobile.Components.Shared;

/// <summary>
/// An <see cref="ErrorBoundary"/> that also hands the exception to the <see cref="CrashReporter"/>, so a render
/// or event-handler error inside a page is contained (the layout stays, the user sees "Something went wrong")
/// and still reaches the server on the next start like a process crash would.
/// </summary>
public sealed class CrashBoundary : ErrorBoundary
{
    [Inject] private CrashReporter Crashes { get; set; } = default!;

    protected override Task OnErrorAsync(Exception exception)
    {
        Crashes.Record(exception, "Blazor");
        return Task.CompletedTask;
    }
}
