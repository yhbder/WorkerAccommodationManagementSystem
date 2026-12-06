namespace Accommodation.Mobile.Services.Device;

public enum ToastKind { Info, Success, Warning, Error }

public sealed record ToastMessage(Guid Id, string Text, ToastKind Kind, DateTime ShownAt);

/// <summary>In-app toasts rendered by ToastHost above the tab bar. Never more than two at once.</summary>
public sealed class ToastService
{
    private readonly List<ToastMessage> _items = [];
    public IReadOnlyList<ToastMessage> Items => _items;
    public event Action? Changed;

    public void Show(string text, ToastKind kind = ToastKind.Info, int durationMs = 3000)
    {
        var msg = new ToastMessage(Guid.NewGuid(), text, kind, DateTime.UtcNow);
        _items.Add(msg);
        while (_items.Count > 2) _items.RemoveAt(0);
        Changed?.Invoke();

        if (kind is ToastKind.Success or ToastKind.Error)
        {
            try { HapticFeedback.Default.Perform(kind == ToastKind.Success ? HapticFeedbackType.Click : HapticFeedbackType.LongPress); }
            catch { /* unsupported on this platform */ }
        }

        _ = Task.Delay(durationMs).ContinueWith(_ => Dismiss(msg.Id));
    }

    public void Success(string text) => Show(text, ToastKind.Success);
    public void Error(string text) => Show(text, ToastKind.Error, 4500);

    public void Dismiss(Guid id)
    {
        if (_items.RemoveAll(m => m.Id == id) > 0) Changed?.Invoke();
    }
}
