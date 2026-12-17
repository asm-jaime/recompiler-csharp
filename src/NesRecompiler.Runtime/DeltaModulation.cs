namespace NesRecompiler.Runtime;

internal sealed class DeltaModulation
{
    private readonly int[] periods = [428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54];
    private byte control;
    private ushort start = 0xC000;
    private int length = 1;
    private int remaining;
    private byte? buffer;
    private byte shift;
    private int bits = 8;
    private const int FirstDendyTick = 1018;
    private const int ResetCycles = 7;
    private int divider = FirstDendyTick - ResetCycles;
    private bool silent = true;
    private long cycle = ResetCycles;
    private long lastTick;
    private long request;
    private long lastTransfer;
    private bool cancelledHalt;
    private bool finishingFetch;

    public int Output { get; private set; }
    public bool Interrupt { get; private set; }
    public ushort Address { get; private set; }
    public bool Active => remaining != 0;
    public bool Ready => finishingFetch || (Active && !buffer.HasValue && cycle >= request);

    public void SoftReset()
    {
        remaining = 0;
        buffer = null;
        finishingFetch = cancelledHalt = Interrupt = false;
        silent = true;
    }

    public bool TakeCancelledHalt()
    {
        var pending = cancelledHalt;
        cancelledHalt = false;
        return pending;
    }

    public void Write(ushort address, byte value)
    {
        switch (address)
        {
            case 0x4010:
                control = value;
                var elapsed = cycle - lastTick;
                if (elapsed <= 1)
                {
                    divider = periods[control & 15] - (int)elapsed;
                }
                if ((value & 128) == 0)
                {
                    Interrupt = false;
                }
                break;
            case 0x4011:
                Output = value & 127;
                break;
            case 0x4012:
                start = (ushort)(0xC000 | (value << 6));
                break;
            case 0x4013:
                length = value * 16 + 1;
                break;
            case 0x4015:
                Interrupt = false;
                if ((value & 16) == 0)
                {
                    cancelledHalt |= Active && lastTransfer == cycle;
                    finishingFetch = Ready;
                    remaining = 0;
                }
                else if (!Active)
                {
                    Restart();
                    request = (cycle + 3) & ~1L;
                }
                break;
        }
    }

    private void Restart()
    {
        Address = start;
        remaining = length;
    }

    public void Accept(byte sample)
    {
        buffer = sample;
        Address = (ushort)((Address + 1) | 0x8000);
        if (finishingFetch)
        {
            finishingFetch = false;
            return;
        }
        if (--remaining == 0)
        {
            cancelledHalt |= bits == 1 && divider == 1;
            if ((control & 64) != 0)
            {
                Restart();
            }
            else if ((control & 128) != 0)
            {
                Interrupt = true;
            }
        }
    }

    public void Clock()
    {
        cycle++;
        if (--divider > 0)
        {
            return;
        }
        lastTick = cycle;
        divider = periods[control & 15];
        if (!silent)
        {
            if ((shift & 1) != 0)
            {
                if (Output <= 125)
                {
                    Output += 2;
                }
            }
            else if (Output >= 2)
            {
                Output -= 2;
            }
        }
        shift >>= 1;
        if (--bits == 0)
        {
            bits = 8;
            silent = !buffer.HasValue;
            shift = buffer.GetValueOrDefault();
            if (buffer.HasValue)
            {
                lastTransfer = cycle;
                buffer = null;
                request = cycle | 1;
            }
        }
    }
}
