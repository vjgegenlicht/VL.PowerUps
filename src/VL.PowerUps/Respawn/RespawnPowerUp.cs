using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.Respawn;

/// <summary>
/// Brings back what vvvv saved on its own, for example after a crash: the backups of the active document or of a whole project folder,
/// next to what is newer in them. What gets replaced is put aside first.
/// </summary>
[ProcessNode(Name = "Respawn")]
public sealed class RespawnPowerUp(NodeContext nodeContext) : PowerUp<RespawnWindow>(nodeContext, "PowerUps.Respawn", PowerUpInfo.Respawn)
{
    protected override RespawnWindow CreateWindow(WindowContext context) => new(context, new Int2(380, 360));

    /// <param name="toggle">Opens or closes the window. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle) => UpdateCore(toggle);
}
