namespace Accommodation.Web.Services.Ui;

public enum ToastKind { Success, Info, Warning, Error }

public sealed record ToastMessage(Guid Id, ToastKind Kind, string Text);

/// <summary>Per-circuit toast queue; ToastHost in the layout renders it.</summary>
public sealed class ToastService
{
    private readonly List<ToastMessage> _items = [];
    public IReadOnlyList<ToastMessage> Items => _items;
    public event Action? Changed;

    public void Success(string text) => Add(ToastKind.Success, text);
    public void Info(string text) => Add(ToastKind.Info, text);
    public void Warning(string text) => Add(ToastKind.Warning, text);
    public void Error(string text) => Add(ToastKind.Error, text);

    private void Add(ToastKind kind, string text)
    {
        var msg = new ToastMessage(Guid.NewGuid(), kind, text);
        _items.Add(msg);
        Changed?.Invoke();
        _ = Task.Delay(kind == ToastKind.Error ? 8000 : 4000).ContinueWith(_ => Remove(msg.Id));
    }

    public void Remove(Guid id)
    {
        if (_items.RemoveAll(m => m.Id == id) > 0) Changed?.Invoke();
    }
}
