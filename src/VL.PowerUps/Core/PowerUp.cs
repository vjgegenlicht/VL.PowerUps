using Microsoft.Extensions.DependencyInjection;
using VL.Core;
using VL.HDE;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.Core;

/// <summary>
/// Base for the nodes in VL.PowerUps.HDE.vl. It registers the power-up's window with vvvv (which then stores
/// its place in the window layout), toggles it on command and calls its Tick.
/// </summary>
public abstract class PowerUp<TWindow> : IDisposable where TWindow : PowerUpWindow
{
    readonly WindowManager _windows;
    readonly IDisposable _registration;
    readonly string _name;
    IObservable<bool>? _toggle;
    IDisposable? _subscription;
    TWindow? _window;
    readonly PowerUpInfo _info;
    int _options = Option.Version;
    bool _comesBack; // it was open when the user switched the power-up off

    /// <param name="name">Identifies the window in the stored layout. Don't change it between versions.</param>
    internal PowerUp(NodeContext nodeContext, string name, PowerUpInfo info)
    {
        _info = info;
        info.Toggle = () => { if (IsOn) Toggle(OpenWindow); };
        info.IsOpen = () => OpenWindow != null;
        info.HasFocus = () => OpenWindow?.ContainsFocus == true;
        _name = name;
        _windows = nodeContext.AppHost.Services.GetRequiredService<WindowManager>();
        _registration = _windows.RegisterWindowFactory(IWindowFactory.FromDelegate(name, context => _window = CreateWindow(context)));
    }

    TWindow? OpenWindow => _window is { IsDisposed: false, Visible: true } open ? open : null;

    /// <summary>The user can switch it off. Then it may not do anything.</summary>
    protected bool IsOn => _info.IsOn;

    protected abstract TWindow CreateWindow(WindowContext context);

    protected void UpdateCore(IObservable<bool>? toggle)
    {
        if (!ReferenceEquals(toggle, _toggle))
        {
            _toggle = toggle;
            _subscription?.Dispose();
            _subscription = toggle?.Subscribe(new Toggler(this));
        }
        var window = OpenWindow;
        if (!IsOn)
        {
            if (window == null) return;
            // Also when vvvv restored it with its layout
            window.Hide();
            _comesBack = true;
            return;
        }
        if (_comesBack)
        {
            _comesBack = false;
            if (window == null) window = Open();
        }
        if (_options != Option.Version)
        {
            _options = Option.Version;
            if (_window is { IsDisposed: false } any) any.OnOptionsChanged();
        }
        window?.Tick();
    }

    /// <param name="open">The window if it is open.</param>
    protected virtual void Toggle(TWindow? open)
    {
        var isByKeys = PowerUpInfo.IsByKeys || GoesIn && Control.ModifierKeys != Keys.None; // the menu is used without
        if (open != null)
        {
            // From the patch the keys lead into the window, and from there they close it
            if (isByKeys && !open.ContainsFocus) open.Begin();
            else open.Hide();
        }
        else if (Open() is { } window && isByKeys && GoesIn) window.Begin();
        else ActivePatch.Current?.Control.Focus(); // keep patching
    }

    /// <summary>Who opens it with a key wants to use it. Not so with a window that is always there.</summary>
    protected virtual bool GoesIn => true;

    protected TWindow? Open()
    {
        var isNew = _window is null or { IsDisposed: true };
        _windows.EnsureWindow(_name);
        if (isNew && _window != null) PlaceInCorner(_window);
        return _window;
    }

    /// <summary>The first time, a window goes to the top right corner of the patch. After that vvvv remembers its place.</summary>
    static void PlaceInCorner(TWindow window)
    {
        if (window.DockState != DockState.Float || window.Pane?.FloatWindow is not { } frame || ActivePatch.Current is not { } patch) return;
        var area = patch.Control.RectangleToScreen(patch.Control.ClientRectangle);
        var margin = window.LogicalToDeviceUnits(16);
        frame.Location = new Point(Math.Max(area.Left, area.Right - frame.Width - margin), area.Top + margin);
    }

    public virtual void Dispose()
    {
        _info.Toggle = null;
        _info.IsOpen = null;
        _info.HasFocus = null;
        _subscription?.Dispose();
        _registration.Dispose();
        _window?.Dispose();
    }

    sealed class Toggler(PowerUp<TWindow> owner) : IObserver<bool>
    {
        public void OnNext(bool value)
        {
            if (owner.IsOn) owner.Toggle(owner.OpenWindow);
        }

        public void OnError(Exception error) { }
        public void OnCompleted() { }
    }
}
