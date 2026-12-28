namespace VL.PowerUps.Minimap;

/// <summary>
/// The times that the coldest and the hottest color stand for: from the fastest to the slowest in the patch, rounded to 1, 2 or 5.
/// Times vary with each frame. So that the colors don't, the range grows at once, but shrinks only when it is far too large or was too large for a while.
/// </summary>
sealed class HeatRange
{
    // Closer together they would turn small differences into extremes, further apart everything of interest would look the same
    const double MinSpan = 10, MaxSpan = 1000;
    const double Shortest = 0.0001; // milliseconds, measuring takes about that long itself

    const int Patience = 10; // samples
    int _tooHigh, _tooLow;

    public double Low { get; private set; }
    public double High { get; private set; }

    public void Reset() => (Low, High, _tooHigh, _tooLow) = (0, 0, 0, 0);

    /// <param name="min">The fastest.</param>
    /// <param name="max">The slowest, or 0 if nothing was measured.</param>
    public void Fit(double min, double max)
    {
        if (max == 0) return;
        max = Math.Max(max, Shortest * MinSpan);
        var high = Round(max, up: true);
        _tooHigh = high < High ? _tooHigh + 1 : 0;
        if (high > High || max < High / 3 || _tooHigh >= Patience) (High, _tooHigh) = (high, 0);
        min = Math.Clamp(min, Math.Max(Shortest, High / MaxSpan), High / MinSpan);
        var low = Round(min, up: false);
        _tooLow = low > Low ? _tooLow + 1 : 0;
        if (low < Low || min > Low * 3 || _tooLow >= Patience) (Low, _tooLow) = (low, 0);
        Low = Math.Max(Low, High / MaxSpan);
    }

    /// <summary>0 for the coldest, 1 for the hottest.</summary>
    public double PositionOf(double time) => High > Low && time > 0 ? Math.Log(time / Low) / Math.Log(High / Low) : 0;

    static double Round(double value, bool up)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(value) + 1e-9));
        ReadOnlySpan<double> steps = [1, 2, 5, 10];
        for (var i = 0; i < 3; i++)
            if (value <= steps[i + 1] * power * 1.000001)
                return (up && value > steps[i] * power * 1.000001 ? steps[i + 1] : steps[i]) * power;
        return 10 * power;
    }
}
