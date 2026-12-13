namespace NesRecompiler.Runtime;

public sealed class Ports
{
    public const ushort PpuControl = 0x2000;
    public const ushort PpuMask = 0x2001;
    public const ushort PpuStatus = 0x2002;
    public const ushort OamAddress = 0x2003;
    public const ushort OamData = 0x2004;
    public const ushort Scroll = 0x2005;
    public const ushort PpuAddress = 0x2006;
    public const ushort PpuData = 0x2007;
    public const ushort OamDma = 0x4014;
    public const ushort AudioStatus = 0x4015;
    public const ushort ControllerOne = 0x4016;
    public const ushort ControllerTwo = 0x4017;
    public const ushort ControllerStrobe = 0x4016;
    public const ushort AudioFrameCounter = 0x4017;
    public const ushort BankSelect = 0x8000;
    public const ushort BankData = 0x8001;
    public const ushort Mirroring = 0xA000;
    public const ushort RamControl = 0xA001;
    public const ushort IrqLatch = 0xC000;
    public const ushort IrqReload = 0xC001;
    public const ushort IrqDisable = 0xE000;
    public const ushort IrqEnable = 0xE001;
}
