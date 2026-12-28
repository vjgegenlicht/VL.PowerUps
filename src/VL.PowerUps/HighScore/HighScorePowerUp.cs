using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.HighScore;

/// <summary>How far the mouse went, how many nodes you placed, and other things nobody needs to know. All on your computer.</summary>
[ProcessNode(Name = "HighScore")]
public sealed class HighScorePowerUp(NodeContext nodeContext) : PowerUp<HighScoreWindow>(nodeContext, "PowerUps.HighScore", PowerUpInfo.HighScore)
{
    readonly Counter _counter = new();
    readonly Badge _badge = new(() => PowerUpInfo.HighScore.Toggle?.Invoke());

    protected override HighScoreWindow CreateWindow(WindowContext context) => new(context, new Int2(700, 560), _counter);

    /// <param name="toggle">Opens or closes the window. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle)
    {
        _counter.Tick(IsOn);
        _badge.Tick(IsOn ? _counter.Unlocked : null);
        UpdateCore(toggle);
    }

    public override void Dispose()
    {
        _badge.Dispose();
        _counter.Dispose();
        base.Dispose();
    }
}
