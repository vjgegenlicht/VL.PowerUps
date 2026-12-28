using VL.Core.Import;
using VL.PowerUps.Core;

namespace VL.PowerUps.Inventory;

/// <summary>One place for all power-ups, so that there is one shortcut to remember. Until it is opened it does nothing.</summary>
[ProcessNode(Name = "Inventory")]
public sealed class InventoryNode : IObserver<bool>, IDisposable
{
    IObservable<bool>? _toggle;
    IDisposable? _subscription;
    InventoryWindow? _window;
    readonly SynchronizationContext? _context = SynchronizationContext.Current;

    /// <param name="toggle">Opens or closes it. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle)
    {
        if (ReferenceEquals(toggle, _toggle)) return;
        _toggle = toggle;
        _subscription?.Dispose();
        _subscription = toggle?.Subscribe(this);
    }

    /// <summary>Not at once: the menu wants to close first.</summary>
    public void OnNext(bool value) => (_context ?? SynchronizationContext.Current)?.Post(_ => Toggle(), null);

    void Toggle()
    {
        if (_window is { IsDisposed: false } open)
        {
            open.Close();
            return;
        }
        if (ActivePatch.Current?.Control.FindForm() is not { } form && (form = Form.ActiveForm) == null) return;
        _window = new InventoryWindow();
        _window.ShowOver(form.TopLevelControl as Form ?? form, ActivePatch.Current?.Control);
    }

    public void OnError(Exception error) { }
    public void OnCompleted() { }

    public void Dispose()
    {
        _subscription?.Dispose();
        _window?.Dispose();
    }
}
