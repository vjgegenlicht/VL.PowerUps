using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.Playtime;

/// <summary>Tells when you patched and on what, from the times of the backups vvvv makes on its own. A help for the memory, not a stopwatch.</summary>
[ProcessNode(Name = "Playtime")]
public sealed class PlaytimePowerUp(NodeContext nodeContext) : PowerUp<PlaytimeWindow>(nodeContext, "PowerUps.Playtime", PowerUpInfo.Playtime)
{
    protected override PlaytimeWindow CreateWindow(WindowContext context) => new(context, new Int2(760, 520));

    /// <param name="toggle">Opens or closes the window. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle) => UpdateCore(toggle);
}
