namespace Ps1Recompiler.Runtime.Hardware;

public enum Activity
{
    VerticalBlank,
    FrameEnd,
    TimerDot,
    TimerLine,
    TimerSystem,
    DiscCommand,
    DiscResponse,
    DiscSector,
    PadTransfer,
    PadAcknowledge,
    Sound,
    Dma0,
    Dma1,
    Dma2,
    Dma3,
    Dma4,
    Dma5,
    Dma6
}

public sealed class Scheduler
{
    private readonly long[] deadlines = new long[Enum.GetValues<Activity>().Length];
    private readonly Action[] actions = new Action[Enum.GetValues<Activity>().Length];

    public Scheduler()
    {
        Array.Fill(deadlines, long.MaxValue);
    }

    public long Now { get; set; }

    public long Next { get; private set; } = long.MaxValue;

    public void Bind(Activity activity, Action action)
    {
        actions[(int)activity] = action;
    }

    public void After(Activity activity, long cycles)
    {
        At(activity, Now + Math.Max(1, cycles));
    }

    public void At(Activity activity, long time)
    {
        deadlines[(int)activity] = time;
        Next = deadlines.Min();
    }

    public void Cancel(Activity activity)
    {
        At(activity, long.MaxValue);
    }

    public bool IsPending(Activity activity)
    {
        return deadlines[(int)activity] != long.MaxValue;
    }

    public void Run(long now)
    {
        while (Next <= now)
        {
            var index = Array.IndexOf(deadlines, Next);
            Now = Next;
            deadlines[index] = long.MaxValue;
            Next = deadlines.Min();
            actions[index]();
        }

        Now = now;
    }
}
