using VL.Core.Import;

namespace VL.PowerUps.Core;

/// <summary>Opens the settings window. The way back for power-ups that are switched off, and the only one for those without a window.</summary>
[ProcessNode(Name = "Settings")]
public sealed class SettingsNode : IObserver<bool>, IDisposable
{
    IObservable<bool>? _open;
    IDisposable? _subscription;
    readonly SynchronizationContext? _context = SynchronizationContext.Current;

    /// <param name="open">Opens it. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? open)
    {
        if (ReferenceEquals(open, _open)) return;
        _open = open;
        _subscription?.Dispose();
        _subscription = open?.Subscribe(this);
    }

    /// <summary>Not at once: the menu wants to close first.</summary>
    public void OnNext(bool value) => (_context ?? SynchronizationContext.Current)?.Post(_ => SettingsDialog.Open(ActivePatch.Current?.Control.FindForm()), null);
    public void OnError(Exception error) { }
    public void OnCompleted() { }
    public void Dispose() => _subscription?.Dispose();
}
