namespace Ps1Recompiler.Runtime.Hardware;

public interface ISerialDevice
{
    void Deselect();

    (byte Reply, bool Acknowledged) Exchange(byte value);
}
