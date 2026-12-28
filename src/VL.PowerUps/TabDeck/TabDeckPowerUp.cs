using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.TabDeck;

/// <summary>
/// Shows all open tabs as small pictures of their patches, grouped by document. They fade the longer one doesn't use them,
/// and those that weren't used for a while can be closed together.
/// </summary>
[ProcessNode(Name = "TabDeck")]
public sealed class TabDeckPowerUp(NodeContext nodeContext) : PowerUp<TabDeckWindow>(nodeContext, "PowerUps.TabDeck", PowerUpInfo.TabDeck)
{
    readonly TabUsage _usage = new(); // counts with the window closed too

    protected override TabDeckWindow CreateWindow(WindowContext context) => new(context, new Int2(360, 420), _usage);

    /// <param name="toggle">Opens or closes the window. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle)
    {
        if (IsOn) _usage.Tick();
        UpdateCore(toggle);
    }
}
