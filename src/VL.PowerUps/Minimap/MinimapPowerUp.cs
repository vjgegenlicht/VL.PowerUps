using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// A map of the whole active patch, like in a strategy game. The frame on it is the part you see right now.
/// Click or drag on the map to go there, turn the mouse wheel to zoom.
/// </summary>
[ProcessNode(Name = "Minimap")]
public sealed class MinimapPowerUp(NodeContext nodeContext) : PowerUp<MinimapWindow>(nodeContext, "PowerUps.Minimap", PowerUpInfo.Minimap)
{
    // Otherwise they would be missing in the Shortcuts dialog until one of them is used
    static MinimapPowerUp() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(MinimapShortcuts).TypeHandle);

    readonly LinkHopper _links = new(); // works with the window closed too
    Sonar? _sonar;

    protected override bool GoesIn => false;

    protected override MinimapWindow CreateWindow(WindowContext context) => new(context, new Int2(320, 220), _links);

    /// <param name="toggle">Opens or closes the minimap. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle)
    {
        if (IsOn)
        {
            _links.Tick();
            if (_links.IsAiming || _sonar != null) (_sonar ??= new Sonar(_links)).Tick();
        }
        UpdateCore(toggle);
    }

    public override void Dispose()
    {
        _links.Dispose();
        _sonar?.Dispose();
        base.Dispose();
    }
}
