namespace Ps1Recompiler.Reference;

public sealed class ReferenceProcessor(byte[] memory)
{
    private readonly uint[] next = new uint[32];
    private int loadRegister;
    private uint loadValue;

    public uint[] Registers { get; } = new uint[32];

    public uint Hi { get; set; }

    public uint Lo { get; set; }

    public uint Run(uint address, int count)
    {
        var following = address + 4;
        for (; count > 0; count--)
        {
            var word = Read(address, 4);
            address = following;
            following += 4;
            var register = loadRegister;
            var value = loadValue;
            loadRegister = 0;
            Registers.CopyTo(next, 0);
            if (register != 0)
            {
                next[register] = value;
            }

            Step(word, address, ref following);
            next[0] = 0;
            next.CopyTo(Registers, 0);
        }

        if (loadRegister != 0)
        {
            Registers[loadRegister] = loadValue;
            loadRegister = 0;
        }

        return address;
    }

    private uint Read(uint address, int size)
    {
        var value = 0u;
        for (var index = 0; index < size; index++)
        {
            value |= (uint)memory[address + index & memory.Length - 1] << index * 8;
        }

        return value;
    }

    private void Write(uint address, uint value, int size)
    {
        for (var index = 0; index < size; index++)
        {
            memory[address + index & memory.Length - 1] = (byte)(value >> index * 8);
        }
    }

    private void Load(int register, uint value)
    {
        loadRegister = register;
        loadValue = value;
    }

    private void Jump(bool taken, uint target, ref uint following)
    {
        if (taken)
        {
            following = target;
        }
    }

    private void Step(uint word, uint delay, ref uint following)
    {
        var source = Registers[word >> 21 & 31];
        var target = Registers[word >> 16 & 31];
        var register = (int)(word >> 16 & 31);
        var immediate = word & 0xFFFF;
        var signed = (uint)(short)word;
        var branch = delay + (signed << 2);
        var address = source + signed;
        switch (word >> 26)
        {
            case 0:
                Special(word, source, target, delay, ref following);
                break;
            case 1:
                Jump((int)source < 0 != ((register & 1) != 0), branch, ref following);
                if ((register & 0x1E) == 16)
                {
                    next[31] = delay + 4;
                }

                break;
            case 2:
                following = delay & 0xF0000000 | (word & 0x3FFFFFF) << 2;
                break;
            case 3:
                following = delay & 0xF0000000 | (word & 0x3FFFFFF) << 2;
                next[31] = delay + 4;
                break;
            case 4:
                Jump(source == target, branch, ref following);
                break;
            case 5:
                Jump(source != target, branch, ref following);
                break;
            case 6:
                Jump((int)source <= 0, branch, ref following);
                break;
            case 7:
                Jump((int)source > 0, branch, ref following);
                break;
            case 9:
                next[register] = address;
                break;
            case 10:
                next[register] = Convert.ToUInt32((int)source < (int)signed);
                break;
            case 11:
                next[register] = Convert.ToUInt32(source < signed);
                break;
            case 12:
                next[register] = source & immediate;
                break;
            case 13:
                next[register] = source | immediate;
                break;
            case 14:
                next[register] = source ^ immediate;
                break;
            case 15:
                next[register] = immediate << 16;
                break;
            case 32:
                Load(register, (uint)(sbyte)Read(address, 1));
                break;
            case 33:
                Load(register, (uint)(short)Read(address & ~1u, 2));
                break;
            case 34:
                var left = (int)(address & 3) + 1;
                Load(register, Merge(next[register], Read(address & ~3u, left), 4 - left, left));
                break;
            case 35:
                Load(register, Read(address & ~3u, 4));
                break;
            case 36:
                Load(register, Read(address, 1));
                break;
            case 37:
                Load(register, Read(address & ~1u, 2));
                break;
            case 38:
                Load(register, Merge(next[register], Read(address, 4 - (int)(address & 3)), 0, 4 - (int)(address & 3)));
                break;
            case 40:
                Write(address, target, 1);
                break;
            case 41:
                Write(address & ~1u, target, 2);
                break;
            case 42:
                var count = (int)(address & 3) + 1;
                Write(address & ~3u, target >> 32 - count * 8, count);
                break;
            case 43:
                Write(address & ~3u, target, 4);
                break;
            case 46:
                Write(address, target, 4 - (int)(address & 3));
                break;
            default:
                throw new NotSupportedException($"{word:X8}");
        }
    }

    private uint Merge(uint current, uint bytes, int position, int count)
    {
        for (var index = 0; index < count; index++)
        {
            var shift = (position + index) * 8;
            current = current & ~(255u << shift) | (bytes >> index * 8 & 255) << shift;
        }

        return current;
    }

    private void Special(uint word, uint source, uint target, uint delay, ref uint following)
    {
        var destination = word >> 11 & 31;
        var shift = (int)(word >> 6 & 31);
        switch (word & 63)
        {
            case 0:
                next[destination] = target << shift;
                break;
            case 2:
                next[destination] = target >> shift;
                break;
            case 3:
                next[destination] = (uint)((int)target >> shift);
                break;
            case 4:
                next[destination] = target << (int)(source & 31);
                break;
            case 6:
                next[destination] = target >> (int)(source & 31);
                break;
            case 7:
                next[destination] = (uint)((int)target >> (int)(source & 31));
                break;
            case 8:
                following = source;
                break;
            case 9:
                following = source;
                next[destination] = delay + 4;
                break;
            case 16:
                next[destination] = Hi;
                break;
            case 17:
                Hi = source;
                break;
            case 18:
                next[destination] = Lo;
                break;
            case 19:
                Lo = source;
                break;
            case 24:
                Split((ulong)((long)(int)source * (int)target));
                break;
            case 25:
                Split((ulong)source * target);
                break;
            case 26:
                DivideSigned((int)source, (int)target);
                break;
            case 27:
                if (target == 0)
                {
                    Lo = uint.MaxValue;
                    Hi = source;
                    break;
                }

                Lo = source / target;
                Hi = source % target;
                break;
            case 33:
                next[destination] = source + target;
                break;
            case 35:
                next[destination] = source - target;
                break;
            case 36:
                next[destination] = source & target;
                break;
            case 37:
                next[destination] = source | target;
                break;
            case 38:
                next[destination] = source ^ target;
                break;
            case 39:
                next[destination] = ~(source | target);
                break;
            case 42:
                next[destination] = Convert.ToUInt32((int)source < (int)target);
                break;
            case 43:
                next[destination] = Convert.ToUInt32(source < target);
                break;
            default:
                throw new NotSupportedException($"{word:X8}");
        }
    }

    private void Split(ulong product)
    {
        Lo = (uint)product;
        Hi = (uint)(product >> 32);
    }

    private void DivideSigned(int source, int target)
    {
        if (target == 0)
        {
            Hi = (uint)source;
            Lo = 1;
            if (source >= 0)
            {
                Lo = uint.MaxValue;
            }

            return;
        }

        Lo = (uint)((long)source / target);
        Hi = (uint)((long)source % target);
    }
}
