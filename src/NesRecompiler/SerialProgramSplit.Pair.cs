using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed partial class SerialProgramSplit
{
    private byte[][] SerialPair()
    {
        var lower = Program.Slice(Page * 15, Page);
        var upper = Program[^Page..];
        var reset = Word(lower[^4..]);
        if (reset is < 0xC000 or > 0xFFB0 || reset != Word(upper[^4..]))
        {
            return [];
        }
        var start = reset - 0xC000;
        var first = lower[start..];
        var second = upper[start..];
        ReadOnlySpan<byte> wait = [0xA2, 2, 0x2C, 2, 0x20, 0x10, 0xFB, 0xCA, 0xD0, 0xF8];
        var ready = first[..32].IndexOf(wait);
        if (first[0] != 0x78 || second[0] != 0x78 || ready < 0 || !second[ready..].StartsWith(wait))
        {
            return [];
        }
        ready += wait.Length;
        if (second[ready..] is not [0x4C, _, >= 0xC0, 0xA9, 0x80, 0x8D, _, >= 0x80 and < 0xA0,
            0x8D, _, >= 0xC0 and < 0xE0, 0x8D, _, >= 0xE0, ..])
        {
            return [];
        }
        var back = Word(second[(ready + 1)..]);
        if (!ResetToFirst(upper[(back - 0xC000)..], back))
        {
            return [];
        }
        var target = reset + ready + 3;
        for (var offset = ready; offset < 192 && offset + 11 <= first.Length; offset++)
        {
            var code = first[offset..];
            if (code is not [0xA9, < 15 and var bank, 0x20, _, >= 0xC0, 0x20, _, >= 0x80 and < 0xC0,
                0x4C, _, >= 0xC0, ..])
            {
                continue;
            }
            var writer = lower[(Word(code[3..]) - 0xC000)..];
            var selector = Word(code[6..]);
            var menu = Program.Slice(bank * Page, Page);
            if (!SerialWrite(writer, 0xE000) || writer[19] != 0x60 ||
                !SwitchToSecond(menu, selector - 0x8000, target))
            {
                continue;
            }
            var size = 16 * Page;
            var left = Program[..size].ToArray();
            var right = Program[size..].ToArray();
            code.Slice(8, 3).CopyTo(left.AsSpan(size - Page + start + offset + 5));
            BinaryPrimitives.WriteUInt16LittleEndian(right.AsSpan(size - Page + start + ready + 1), (ushort)target);
            var builder = new GameImage();
            return [builder.Create(1, cartridge.VerticalMirroring, left, []),
                builder.Create(1, cartridge.VerticalMirroring, right, [])];
        }
        return [];
    }

    private bool ResetToFirst(ReadOnlySpan<byte> code, int address)
    {
        if (!CopiesSwitch(code, address) || code[13..] is not [0xA9, 0, ..] ||
            code[30..] is not [0x6C, 0xFC, 0xFF, ..])
        {
            return false;
        }
        for (var offset = 15; offset < 30; offset += 3)
        {
            if (code[offset] != 0x8D || (Word(code[(offset + 1)..]) & 0xE000) != 0xA000)
            {
                return false;
            }
        }
        return true;
    }

    private bool SwitchToSecond(ReadOnlySpan<byte> menu, int start, int entry)
    {
        for (var offset = start; offset < start + 512 && offset + 37 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (CopiesSwitch(code, 0x8000 + offset) && code[13..] is [0xA9, >= 16 and < 32, ..] &&
                SerialWrite(code[15..], 0xA000) && code[34] == 0x4C && Word(code[35..]) == entry)
            {
                return true;
            }
        }
        return false;
    }

    private bool CopiesSwitch(ReadOnlySpan<byte> code, int address) =>
        code.Length >= 33 && code is [0xA2, >= 23, 0xBD, _, _, 0x95, var destination, 0xCA, 0x10, 0xF8,
            0x4C, var jump, 0, ..] && jump == destination && Word(code[3..]) == address + 13;

    private bool SerialWrite(ReadOnlySpan<byte> code, int register)
    {
        if (code.Length < 20)
        {
            return false;
        }
        for (var offset = 0; offset < 20; offset += 4)
        {
            if (code[offset] != 0x8D || (Word(code[(offset + 1)..]) & 0xE000) != register ||
                offset < 16 && code[offset + 3] != 0x4A)
            {
                return false;
            }
        }
        return true;
    }
}
