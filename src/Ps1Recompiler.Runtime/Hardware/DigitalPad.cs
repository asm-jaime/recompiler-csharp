namespace Ps1Recompiler.Runtime.Hardware;

public sealed class DigitalPad : ISerialDevice
{
    private int step;

    public PadButtons Pressed { get; set; }

    public void Deselect()
    {
        step = 0;
    }

    public (byte Reply, bool Acknowledged) Exchange(byte value)
    {
        var buttons = ~(int)Pressed;
        switch (step)
        {
            case 0 when value == 1:
                step = 1;
                return (0xFF, true);
            case 1 when value == 0x42:
                step = 2;
                return (0x41, true);
            case 2:
                step = 3;
                return (0x5A, true);
            case 3:
                step = 4;
                return ((byte)buttons, true);
            case 4:
                step = 5;
                return ((byte)(buttons >> 8), false);
            default:
                step = 5;
                return (0xFF, false);
        }
    }
}
