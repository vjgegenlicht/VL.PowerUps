using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.SavePoint;

/// <summary>
/// Lists the open documents with unsaved changes and how much was changed in them. Each can be saved or reset right there,
/// so that there is nothing left to ask when vvvv gets closed.
/// </summary>
[ProcessNode(Name = "SavePoint")]
public sealed class SavePointPowerUp(NodeContext nodeContext) : PowerUp<SavePointWindow>(nodeContext, "PowerUps.SavePoint", PowerUpInfo.SavePoint)
{
    protected override SavePointWindow CreateWindow(WindowContext context) => new(context, new Int2(340, 260));

    /// <param name="toggle">Opens or closes the window. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle) => UpdateCore(toggle);
}
