using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// Gets around in the running application: from the root to any nested process node and back, by arrow keys, mouse or typing a name.
/// </summary>
[ProcessNode(Name = "FastTravel")]
public sealed class FastTravelPowerUp(NodeContext nodeContext) : PowerUp<FastTravelWindow>(nodeContext, "PowerUps.FastTravel", PowerUpInfo.FastTravel)
{
    readonly Traveler _traveler = new(); // knows where the user was, with the window closed too
    readonly Trigger _back = new(), _root = new();

    protected override FastTravelWindow CreateWindow(WindowContext context) => new(context, new Int2(560, 440), _traveler);

    /// <param name="toggle">Opens the window and puts the cursor into it. In the window it goes back to the previous patch. Connect the On Execute output of a Command node.</param>
    /// <param name="back">Goes to the previous patch, and to the one before when called again.</param>
    /// <param name="root">Goes to the root of the application.</param>
    public void Update(IObservable<bool>? toggle, IObservable<bool>? back, IObservable<bool>? root)
    {
        _back.Connect(back, _traveler.GoBack);
        _root.Connect(root, () => GoToRoot(_traveler));
        _traveler.KeepsTabs = Options.KeepTabs.IsOn;
        if (IsOn) _traveler.Tick();
        UpdateCore(toggle);
    }

    protected override void Toggle(FastTravelWindow? open)
    {
        if (open == null)
        {
            Open()?.Begin();
        }
        else if (open.ContainsFocus)
        {
            open.End();
            _traveler.GoBack();
        }
        else open.Begin();
    }

    internal static void GoToRoot(Traveler traveler)
    {
        var map = new AppMap();
        map.Update(TimeSpan.Zero); // the root is all that's needed
        var path = ActivePatch.InstancePath?.Reverse().ToList();
        var root = path is [var first, ..] ? map.Roots.Find(r => r.Id == first) : default;
        if (root == default)
        {
            var document = ActivePatch.Current?.Canvas.Document.UniqueId.DocumentId;
            root = map.Roots.Find(r => r.Id.DocumentId == document);
            if (root == default) root = map.Roots.FirstOrDefault();
        }
        if (root != default && map.Get(root.Target) is { } patch) traveler.GoTo(patch.Canvas, [root.Id], path is { Count: > 1 } && path[0] == root.Id ? path[1] : null);
    }

    public override void Dispose()
    {
        _back.Dispose();
        _root.Dispose();
        base.Dispose();
    }

    /// <summary>Runs something when a Command node executes.</summary>
    sealed class Trigger : IObserver<bool>, IDisposable
    {
        IObservable<bool>? _source;
        IDisposable? _subscription;
        Action? _action;

        public void Connect(IObservable<bool>? source, Action action)
        {
            _action = action;
            if (ReferenceEquals(source, _source)) return;
            _source = source;
            _subscription?.Dispose();
            _subscription = source?.Subscribe(this);
        }

        public void OnNext(bool value) => _action?.Invoke();
        public void OnError(Exception error) { }
        public void OnCompleted() { }
        public void Dispose() => _subscription?.Dispose();
    }
}
