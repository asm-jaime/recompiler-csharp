using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ps1Recompiler.Runtime.Processor;

public sealed class Cpu
{
    public const int RamSize = 0x200000;
    private const uint RamWindow = 0x800000;
    private const uint SegmentMask = 0x1FFFFFFF;
    private const uint IsolateCache = 0x10000;
    public uint At, V0, V1, A0, A1, A2, A3, T0, T1, T2, T3, T4, T5, T6, T7;
    public uint S0, S1, S2, S3, S4, S5, S6, S7, T8, T9, K0, K1, Gp, Sp, Fp, Ra, Hi, Lo;
    public uint ProgramCounter = 0xBFC00000;
    public uint Status = 0x10900000;
    public uint Cause;
    public uint ExceptionAddress;
    public uint BadAddress;
    public long Cycles;
    public readonly GeometryEngine Geometry = new();
    private readonly byte[] ram;
    private readonly byte[] scratchpad = new byte[1024];
    private readonly byte[] codeWords;
    private readonly CodeCache code;
    private readonly IDevices devices;
    private readonly uint[] controls = new uint[32];

    public Cpu(byte[] ram, IDevices devices, CodeCache code)
    {
        this.ram = ram;
        this.devices = devices;
        this.code = code;
        codeWords = code.CoveredWords;
    }

    public bool InterruptReady => (Status & 1) != 0 && (Status & Cause & 0xFF00) != 0;

    public bool MustLeave => Cycles >= devices.NextEvent || InterruptReady || code.Overwritten;

    public void Spend(int cycles)
    {
        Cycles += cycles;
    }

    public void SetInterruptLine(bool active)
    {
        Cause &= ~0x400u;
        if (active)
        {
            Cause |= 0x400;
        }
    }

    public uint Raise(uint reason, uint address, bool delayed)
    {
        Cause = Cause & 0xFF00 | reason << 2;
        ExceptionAddress = address;
        if (delayed)
        {
            ExceptionAddress -= 4;
            Cause |= 0x80000000;
        }

        Status = Status & ~0x3Fu | (Status & 15) << 2;
        if ((Status & 0x400000) != 0)
        {
            return 0xBFC00180;
        }

        return 0x80000080;
    }

    public void ReturnFromException()
    {
        Status = Status & ~15u | Status >> 2 & 15;
    }

    public uint ReadControl(int register)
    {
        return register switch
        {
            8 => BadAddress,
            12 => Status,
            13 => Cause,
            14 => ExceptionAddress,
            15 => 2,
            _ => controls[register]
        };
    }

    public void WriteControl(int register, uint value)
    {
        switch (register)
        {
            case 12:
                Status = value;
                break;
            case 13:
                Cause = Cause & ~0x300u | value & 0x300;
                break;
            case 14:
                ExceptionAddress = value;
                break;
            default:
                controls[register] = value;
                break;
        }
    }

    public uint LessSigned(uint left, uint right)
    {
        return Convert.ToUInt32((int)left < (int)right);
    }

    public uint LessUnsigned(uint left, uint right)
    {
        return Convert.ToUInt32(left < right);
    }

    public uint AddChecked(uint left, uint right, uint address, bool delayed)
    {
        var sum = left + right;
        if (((left ^ sum) & (right ^ sum) & 0x80000000) != 0)
        {
            throw new GuestException(Raise(12, address, delayed));
        }

        return sum;
    }

    public uint SubtractChecked(uint left, uint right, uint address, bool delayed)
    {
        var difference = left - right;
        if (((left ^ right) & (left ^ difference) & 0x80000000) != 0)
        {
            throw new GuestException(Raise(12, address, delayed));
        }

        return difference;
    }

    public void MultiplySigned(uint left, uint right)
    {
        var product = (long)(int)left * (int)right;
        Lo = (uint)product;
        Hi = (uint)(product >> 32);
    }

    public void MultiplyUnsigned(uint left, uint right)
    {
        var product = (ulong)left * right;
        Lo = (uint)product;
        Hi = (uint)(product >> 32);
    }

    public void DivideSigned(uint left, uint right)
    {
        if (right == 0)
        {
            Hi = left;
            Lo = 0xFFFFFFFF;
            if ((int)left < 0)
            {
                Lo = 1;
            }
        }
        else if (left == 0x80000000 && right == 0xFFFFFFFF)
        {
            Hi = 0;
            Lo = 0x80000000;
        }
        else
        {
            Lo = (uint)((int)left / (int)right);
            Hi = (uint)((int)left % (int)right);
        }
    }

    public void DivideUnsigned(uint left, uint right)
    {
        if (right == 0)
        {
            Hi = left;
            Lo = 0xFFFFFFFF;
        }
        else
        {
            Lo = left / right;
            Hi = left % right;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Read32(uint address)
    {
        var physical = address & SegmentMask;
        if (physical < RamWindow && (address & 3) == 0)
        {
            return Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), physical & RamSize - 1));
        }

        return ReadSlow(address, 4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Read16(uint address)
    {
        var physical = address & SegmentMask;
        if (physical < RamWindow && (address & 1) == 0)
        {
            return Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), physical & RamSize - 1));
        }

        return ReadSlow(address, 2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Read8(uint address)
    {
        var physical = address & SegmentMask;
        if (physical < RamWindow)
        {
            return Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), physical & RamSize - 1);
        }

        return ReadSlow(address, 1);
    }

    public uint ReadSigned16(uint address)
    {
        return (uint)(short)Read16(address);
    }

    public uint ReadSigned8(uint address)
    {
        return (uint)(sbyte)Read8(address);
    }

    public void Write32(uint address, uint value)
    {
        Write(address, value, 4);
    }

    public void Write16(uint address, uint value)
    {
        Write(address, value, 2);
    }

    public void Write8(uint address, uint value)
    {
        Write(address, value, 1);
    }

    public uint ReadLeft(uint address, uint current)
    {
        var word = Read32(address & ~3u);
        var shift = (int)(address & 3) * 8;
        return current & 0x00FFFFFFu >> shift | word << 24 - shift;
    }

    public uint ReadRight(uint address, uint current)
    {
        var word = Read32(address & ~3u);
        var shift = (int)(address & 3) * 8;
        return current & ~(0xFFFFFFFF >> shift) | word >> shift;
    }

    public void WriteLeft(uint address, uint value)
    {
        var aligned = address & ~3u;
        var shift = (int)(address & 3) * 8;
        Write32(aligned, Read32(aligned) & 0xFFFFFF00u << shift | value >> 24 - shift);
    }

    public void WriteRight(uint address, uint value)
    {
        var aligned = address & ~3u;
        var shift = (int)(address & 3) * 8;
        Write32(aligned, Read32(aligned) & ~(0xFFFFFFFF << shift) | value << shift);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Write(uint address, uint value, int size)
    {
        var physical = address & SegmentMask;
        if (physical >= RamWindow || (address & (uint)(size - 1)) != 0 || (Status & IsolateCache) != 0)
        {
            WriteSlow(address, value, size);
            return;
        }

        physical &= RamSize - 1;
        ref var destination = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(ram), physical);
        switch (size)
        {
            case 4:
                Unsafe.WriteUnaligned(ref destination, value);
                break;
            case 2:
                Unsafe.WriteUnaligned(ref destination, (ushort)value);
                break;
            default:
                destination = (byte)value;
                break;
        }

        if (codeWords[physical >> 2] != 0)
        {
            code.Invalidate(physical);
        }
    }

    private void Align(uint address, int size, uint reason)
    {
        if ((address & (uint)(size - 1)) != 0)
        {
            BadAddress = address;
            throw new GuestException(Raise(reason, ProgramCounter, false));
        }
    }

    private uint ReadSlow(uint address, int size)
    {
        Align(address, size, 4);
        var physical = address & SegmentMask;
        if (physical - 0x1F800000 < 1024)
        {
            var offset = (int)physical & 1023;
            return size switch
            {
                4 => BitConverter.ToUInt32(scratchpad, offset),
                2 => BitConverter.ToUInt16(scratchpad, offset),
                _ => scratchpad[offset]
            };
        }

        return devices.Read(physical, size);
    }

    private void WriteSlow(uint address, uint value, int size)
    {
        Align(address, size, 5);
        if ((Status & IsolateCache) != 0)
        {
            return;
        }

        var physical = address & SegmentMask;
        if (physical - 0x1F800000 < 1024)
        {
            var destination = scratchpad.AsSpan((int)physical & 1023, size);
            switch (size)
            {
                case 4:
                    BitConverter.TryWriteBytes(destination, value);
                    break;
                case 2:
                    BitConverter.TryWriteBytes(destination, (ushort)value);
                    break;
                default:
                    destination[0] = (byte)value;
                    break;
            }

            return;
        }

        devices.Write(physical, value, size);
    }
}
