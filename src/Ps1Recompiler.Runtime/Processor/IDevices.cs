namespace Ps1Recompiler.Runtime.Processor;

public interface IDevices
{
    long NextEvent => long.MaxValue;

    uint Read(uint address, int size);

    void Write(uint address, uint value, int size);
}
