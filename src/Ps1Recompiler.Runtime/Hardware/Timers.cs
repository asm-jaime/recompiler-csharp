namespace Ps1Recompiler.Runtime.Hardware;

public sealed class Timers
{
    private readonly Counter[] counters = new Counter[3];
    private readonly Scheduler scheduler;
    private readonly Interrupts interrupts;
    private readonly VideoTiming timing;
    private readonly Gpu gpu;

    private sealed class Counter
    {
        public long Value;
        public uint Target;
        public uint Mode = 0x400;
        public long Updated;
        public long Remainder;
        public bool Waiting;
        public bool Fired;
    }

    public Timers(Scheduler scheduler, Interrupts interrupts, VideoTiming timing, Gpu gpu)
    {
        this.scheduler = scheduler;
        this.interrupts = interrupts;
        this.timing = timing;
        this.gpu = gpu;
        for (var index = 0; index < counters.Length; index++)
        {
            var selected = index;
            counters[index] = new Counter();
            scheduler.Bind(Activity.TimerDot + index, () => Refresh(selected));
        }
    }

    public uint Read(uint offset)
    {
        var index = (int)(offset >> 4);
        if (index > 2)
        {
            return 0;
        }

        Advance(index);
        var counter = counters[index];
        switch (offset & 15)
        {
            case 0:
                return (uint)counter.Value;
            case 4:
                var mode = counter.Mode;
                counter.Mode &= ~0x1800u;
                return mode;
            case 8:
                return counter.Target;
            default:
                return 0;
        }
    }

    public void Write(uint offset, uint value)
    {
        var index = (int)(offset >> 4);
        if (index > 2)
        {
            return;
        }

        Advance(index);
        var counter = counters[index];
        switch (offset & 15)
        {
            case 0:
                counter.Value = value & 0xFFFF;
                break;
            case 4:
                counter.Mode = value & 0x3FF | 0x400;
                counter.Value = 0;
                counter.Remainder = 0;
                counter.Fired = false;
                counter.Waiting = index == 1 && (value & 7) == 7;
                break;
            case 8:
                counter.Target = value & 0xFFFF;
                break;
        }

        Plan(index);
    }

    public void VerticalBlank()
    {
        Advance(1);
        var counter = counters[1];
        if ((counter.Mode & 1) != 0)
        {
            if ((counter.Mode & 6) is 2 or 4)
            {
                counter.Value = 0;
            }

            counter.Waiting = false;
        }

        Plan(1);
    }

    private void Refresh(int index)
    {
        Advance(index);
        Plan(index);
    }

    private (long Numerator, long Denominator) Rate(int index)
    {
        var mode = counters[index].Mode;
        return index switch
        {
            0 when (mode & 0x100) != 0 => (timing.ClockNumerator, VideoTiming.ClockDenominator * gpu.DotDivider),
            1 when (mode & 0x100) != 0 => (timing.ClockNumerator, VideoTiming.ClockDenominator * timing.ClocksPerLine),
            2 when (mode & 0x200) != 0 => (1, 8),
            _ => (1, 1)
        };
    }

    private bool IsStopped(int index)
    {
        var counter = counters[index];
        return counter.Waiting || index == 2 && (counter.Mode & 7) is 1 or 7;
    }

    private void Advance(int index)
    {
        var counter = counters[index];
        var elapsed = scheduler.Now - counter.Updated;
        counter.Updated = scheduler.Now;
        if (elapsed <= 0 || IsStopped(index))
        {
            return;
        }

        var (numerator, denominator) = Rate(index);
        var total = elapsed * numerator + counter.Remainder;
        counter.Remainder = total % denominator;
        var ticks = total / denominator;
        if (ticks == 0)
        {
            return;
        }

        var before = counter.Value;
        var after = before + ticks;
        var resetsAtTarget = (counter.Mode & 8) != 0 && before <= counter.Target;
        if (before < counter.Target && after >= counter.Target || resetsAtTarget && after >= counter.Target || after - 0x10000 >= counter.Target)
        {
            counter.Mode |= 0x800;
            Fire(index, 0x10);
        }

        if (resetsAtTarget)
        {
            counter.Value = after;
            if (after >= counter.Target)
            {
                counter.Value = after % Math.Max(1, counter.Target);
            }

            return;
        }

        if (after >= 0xFFFF)
        {
            counter.Mode |= 0x1000;
            Fire(index, 0x20);
        }

        counter.Value = after & 0xFFFF;
    }

    private void Fire(int index, uint enable)
    {
        var counter = counters[index];
        if ((counter.Mode & enable) == 0 || counter.Fired && (counter.Mode & 0x40) == 0)
        {
            return;
        }

        counter.Fired = true;
        if ((counter.Mode & 0x80) != 0)
        {
            counter.Mode ^= 0x400;
            if ((counter.Mode & 0x400) != 0)
            {
                return;
            }
        }

        interrupts.Request(InterruptSource.TimerDot + index);
    }

    private void Plan(int index)
    {
        var counter = counters[index];
        var activity = Activity.TimerDot + index;
        if ((counter.Mode & 0x30) == 0 || IsStopped(index) || counter.Fired && (counter.Mode & 0x40) == 0)
        {
            scheduler.Cancel(activity);
            return;
        }

        var ticks = 0x10000 - counter.Value;
        if ((counter.Mode & 0x20) != 0 && counter.Value < 0xFFFF)
        {
            ticks = 0xFFFF - counter.Value;
        }

        if (counter.Value < counter.Target)
        {
            ticks = Math.Min(ticks, counter.Target - counter.Value);
        }

        var (numerator, denominator) = Rate(index);
        scheduler.After(activity, (ticks * denominator - counter.Remainder + numerator - 1) / numerator);
    }
}
