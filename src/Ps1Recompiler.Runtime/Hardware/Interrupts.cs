namespace Ps1Recompiler.Runtime.Hardware;

public enum InterruptSource
{
    VerticalBlank,
    Graphics,
    Disc,
    Dma,
    TimerDot,
    TimerLine,
    TimerSystem,
    Pad,
    Serial,
    Sound
}

public sealed class Interrupts
{
    private uint status;
    private uint mask;

    public event Action<bool>? LineChanged;

    public uint Status => status;

    public uint Mask => mask;

    public void Request(InterruptSource source)
    {
        status |= 1u << (int)source;
        Update();
    }

    public void Acknowledge(uint value)
    {
        status &= value;
        Update();
    }

    public void SetMask(uint value)
    {
        mask = value & 0x7FF;
        Update();
    }

    private void Update()
    {
        LineChanged?.Invoke((status & mask) != 0);
    }
}
