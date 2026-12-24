using System.Buffers.Binary;
using System.Text;
using Ps1Recompiler.Runtime.Disc;
using Ps1Recompiler.Runtime.Hardware;
using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Runtime;

public sealed class Ps1Console : IDevices
{
    public const int BiosSize = 0x80000;
    public const uint ModMemoryAddress = 0x9F100000;
    public const int ModMemorySize = 0x100000;
    private const uint ModMemoryStart = ModMemoryAddress & 0x1FFFFFFF;
    private const uint ShellEntry = 0x80030000;
    private readonly byte[] ram = new byte[Cpu.RamSize];
    private readonly byte[] bios;
    private readonly uint[] memoryControl = new uint[16];
    private readonly StringBuilder line = new();
    private readonly VideoTiming timing = new();
    private readonly Scheduler scheduler = new();
    private readonly Interrupts interrupts = new();
    private readonly Timers timers;
    private readonly DmaController dma;
    private readonly VideoDecoder decoder = new();
    private readonly SerialPort serial;
    private uint memorySize = 0xB88;
    private uint cacheControl;
    private bool frameDone;
    private bool shellSkipped;

    public Ps1Console(byte[] bios, IDiscImage? disc, string region, IRecompiledProgram? program = null, byte[]? card = null)
    {
        if (bios.Length != BiosSize)
        {
            throw new InvalidDataException($"Expected a 512 KiB PlayStation BIOS and found {bios.Length} bytes.");
        }

        this.bios = bios;
        Code = new CodeCache(ram, bios);
        Cpu = new Cpu(ram, this, Code);
        interrupts.LineChanged += Cpu.SetInterruptLine;
        Gpu = new Gpu(interrupts, timing, scheduler);
        Spu = new Spu(scheduler, interrupts);
        Drive = new DiscDrive(disc, region, scheduler, interrupts, Spu);
        Card = new MemoryCard(card);
        timers = new Timers(scheduler, interrupts, timing, Gpu);
        dma = new DmaController(ram, Code.CoveredWords, Code.Invalidate, scheduler, interrupts, Gpu, decoder, Drive, Spu);
        serial = new SerialPort(scheduler, interrupts, [Pad, new DigitalPad()], [Card, new MemoryCard()]);
        scheduler.Bind(Activity.VerticalBlank, StartBlank);
        scheduler.Bind(Activity.FrameEnd, EndFrame);
        PlanFrame();
        Code.Hook(0xA0, cpu => Watch(cpu, 0x3C));
        Code.Hook(0xB0, cpu => Watch(cpu, 0x3D));
        Code.Hook(ShellEntry, SkipShell);
        program?.Register(Code);
    }

    public long NextEvent => scheduler.Next;

    public Cpu Cpu { get; }

    public CodeCache Code { get; }

    public Gpu Gpu { get; }

    public Spu Spu { get; }

    public DiscDrive Drive { get; }

    public DigitalPad Pad { get; } = new();

    public MemoryCard Card { get; }

    public double FrameRate => timing.FrameRate;

    public long Frame { get; private set; }

    public long BlocksRun { get; private set; }

    public long DiscBlocksRun { get; private set; }

    public Action<string>? Console { get; set; }

    public Span<byte> Memory => ram;

    public byte[] ModMemory { get; } = new byte[ModMemorySize];

    public void RunFrame()
    {
        frameDone = false;
        while (!frameDone)
        {
            Step();
        }
    }

    public void AdvanceDevices()
    {
        if (Cpu.Cycles >= scheduler.Next)
        {
            scheduler.Run(Cpu.Cycles);
        }
    }

    public void Step()
    {
        AdvanceDevices();
        var block = Code.Find(Cpu.ProgramCounter);
        if (Cpu.InterruptReady && !new Instruction(Code.ReadWord(block.Address) ?? 0).IsGeometryCommand)
        {
            Cpu.ProgramCounter = Cpu.Raise(0, Cpu.ProgramCounter, false);
            block = Code.Find(Cpu.ProgramCounter);
        }

        Code.Overwritten = false;
        BlocksRun++;
        if (block.FromDisc)
        {
            DiscBlocksRun++;
        }

        try
        {
            Cpu.ProgramCounter = block.Run(Cpu);
        }
        catch (GuestException failure)
        {
            Cpu.ProgramCounter = failure.Vector;
        }

        Cpu.Cycles += block.Cost;
    }

    public uint Read(uint address, int size)
    {
        scheduler.Now = Cpu.Cycles;
        if (address - 0x1FC00000 < BiosSize)
        {
            var offset = (int)(address - 0x1FC00000);
            return size switch
            {
                4 => BinaryPrimitives.ReadUInt32LittleEndian(bios.AsSpan(offset)),
                2 => BinaryPrimitives.ReadUInt16LittleEndian(bios.AsSpan(offset)),
                _ => bios[offset]
            };
        }

        if (address == 0x1FFE0130)
        {
            return cacheControl;
        }

        if (address - ModMemoryStart < ModMemorySize)
        {
            var value = 0u;
            for (var index = 0; index < size; index++)
            {
                value |= (uint)ModMemory[address - ModMemoryStart + index] << index * 8;
            }

            return value;
        }

        if (address - 0x1F801000 >= 0x1000)
        {
            return 0xFFFFFFFF >> 32 - size * 8;
        }

        var port = address & 0xFFF;
        if (port is >= 0xC00)
        {
            if (size == 4)
            {
                return (uint)(Spu.Read(port - 0xC00) | Spu.Read(port - 0xBFE) << 16);
            }

            return (uint)(Spu.Read(port - 0xC00 & ~1u) >> (int)(port & 1) * 8);
        }

        if (port is >= 0x800 and < 0x804)
        {
            var value = 0u;
            for (var index = 0; index < size; index++)
            {
                var register = port & 3;
                if (register != 2)
                {
                    register = register + (uint)index & 3;
                }

                value |= (uint)Drive.Read(register) << index * 8;
            }

            return value;
        }

        var shift = (int)(port & 3) * 8;
        if (port is >= 0x40 and < 0x50)
        {
            return serial.Read(port - 0x40) & 0xFFFFFFFF >> 32 - size * 8;
        }

        return ReadPort(port & ~3u) >> shift & 0xFFFFFFFF >> 32 - size * 8;
    }

    public void Write(uint address, uint value, int size)
    {
        scheduler.Now = Cpu.Cycles;
        if (address == 0x1FFE0130)
        {
            cacheControl = value;
            return;
        }

        if (address - ModMemoryStart < ModMemorySize)
        {
            for (var index = 0; index < size; index++)
            {
                ModMemory[address - ModMemoryStart + index] = (byte)(value >> index * 8);
            }

            return;
        }

        if (address - 0x1F801000 >= 0x1000)
        {
            return;
        }

        var port = address & 0xFFF;
        if (port >= 0xC00)
        {
            Spu.Write(port - 0xC00 & ~1u, (ushort)value);
            if (size == 4)
            {
                Spu.Write(port - 0xBFE, (ushort)(value >> 16));
            }

            return;
        }

        if (port is >= 0x800 and < 0x804)
        {
            Drive.Write(port & 3, (byte)value);
            return;
        }

        if (port is >= 0x40 and < 0x50)
        {
            serial.Write(port - 0x40, value);
            return;
        }

        if (port is >= 0x80 and < 0x100 && size < 4)
        {
            var shift = (int)(port & 3) * 8;
            var mask = 0xFFFFFFFF >> 32 - size * 8 << shift;
            value = dma.Read((port & ~3u) - 0x80) & ~mask | value << shift & mask;
            if ((port & ~3u) == 0xF4)
            {
                value &= 0x00FFFFFF | mask;
            }
        }

        WritePort(port & ~3u, value, port & 3);
    }

    private uint ReadPort(uint port)
    {
        return port switch
        {
            < 0x40 => memoryControl[port >> 2],
            0x60 => memorySize,
            0x70 => interrupts.Status,
            0x74 => interrupts.Mask,
            >= 0x80 and < 0x100 => dma.Read(port - 0x80),
            >= 0x100 and < 0x130 => timers.Read(port - 0x100),
            0x810 => Gpu.ReadData(),
            0x814 => Gpu.ReadStatus(),
            0x820 => ReadDecoder(),
            0x824 => decoder.ReadStatus(),
            _ => 0
        };
    }

    private uint ReadDecoder()
    {
        decoder.TryRead(out var value);
        return value;
    }

    private void WritePort(uint port, uint value, uint offset)
    {
        switch (port)
        {
            case < 0x40:
                memoryControl[port >> 2] = value;
                break;
            case 0x60:
                memorySize = value;
                break;
            case 0x70:
                interrupts.Acknowledge(value << (int)offset * 8 | (1u << (int)offset * 8) - 1);
                break;
            case 0x74:
                interrupts.SetMask(value);
                break;
            case >= 0x80 and < 0x100:
                dma.Write(port - 0x80, value);
                break;
            case >= 0x100 and < 0x130:
                timers.Write(port - 0x100, value);
                break;
            case 0x810:
                Gpu.WriteCommand(value);
                break;
            case 0x814:
                Gpu.WriteDisplay(value);
                break;
            case 0x820:
                decoder.WriteData(value);
                break;
            case 0x824:
                decoder.WriteControl(value);
                break;
        }
    }

    private void PlanFrame()
    {
        scheduler.At(Activity.VerticalBlank, timing.FrameStart + timing.LineCycles(timing.VisibleLines));
        scheduler.At(Activity.FrameEnd, timing.FrameStart + timing.FrameCycles);
    }

    private void StartBlank()
    {
        interrupts.Request(InterruptSource.VerticalBlank);
        timers.VerticalBlank();
        Frame++;
        frameDone = true;
    }

    private void EndFrame()
    {
        timing.FrameStart = scheduler.Now;
        Gpu.EndFrame();
        PlanFrame();
    }

    private uint? Watch(Cpu cpu, uint function)
    {
        if (cpu.T1 == function)
        {
            var character = (char)(cpu.A0 & 127);
            if (character != '\n')
            {
                line.Append(character);
            }
            else
            {
                Console?.Invoke(line.ToString());
                line.Clear();
            }
        }

        return null;
    }

    private uint? SkipShell(Cpu cpu)
    {
        if (shellSkipped)
        {
            return null;
        }

        shellSkipped = true;
        return cpu.Ra;
    }
}
