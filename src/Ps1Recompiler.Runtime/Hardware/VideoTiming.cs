namespace Ps1Recompiler.Runtime.Hardware;

public sealed class VideoTiming
{
    public const int ProcessorClock = 33868800;
    public const long ClockDenominator = 451584;

    public bool IsPal { get; set; }

    public long ClockNumerator => IsPal switch
    {
        true => 709379,
        _ => 715909
    };

    public int ClocksPerLine => IsPal switch
    {
        true => 3406,
        _ => 3413
    };

    public int LinesPerFrame => IsPal switch
    {
        true => 314,
        _ => 263
    };

    public int VisibleLines => IsPal switch
    {
        true => 288,
        _ => 240
    };

    public long FrameStart { get; set; }

    public long FrameCycles => LineCycles(LinesPerFrame);

    public double FrameRate => (double)ProcessorClock / FrameCycles;

    public long LineCycles(int lines)
    {
        return lines * ClocksPerLine * ClockDenominator / ClockNumerator;
    }

    public int CurrentLine(long now)
    {
        return (int)Math.Min(LinesPerFrame - 1, (now - FrameStart) * ClockNumerator / (ClockDenominator * ClocksPerLine));
    }
}
