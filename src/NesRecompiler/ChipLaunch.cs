using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class ChipLaunch(NromCartridge cartridge)
{
    private readonly byte[] program = new byte[65536];
    private readonly List<byte> code = [];

    public byte[] Extract(ushort register, ReadOnlySpan<byte> record, int option, ReadOnlySpan<byte> setup, byte[] area)
    {
        var mapping = new MappedGame(cartridge);
        var mapper = mapping.CreateMapper();
        mapper.Write(register, 0, 0);
        var selected = mapping.Program(mapper);
        var vector = Word(record, 21);
        var high = (vector & 0xFF00) | ((vector + 1) & 255);
        var entry = selected[vector % selected.Length] | (selected[high % selected.Length] << 8);
        if (vector < 0x8000 || entry is < 0x8000 or >= 0xFFFA)
        {
            throw new InvalidDataException("Invalid chip game vector.");
        }
        selected.CopyTo(program.AsSpan(32768));
        if (selected.Length == 16384)
        {
            selected.CopyTo(program.AsSpan(49152));
        }
        if (setup.Length > 0x1000)
        {
            throw new InvalidDataException("Chip setup extends outside the startup bank.");
        }
        setup.CopyTo(program.AsSpan(0x4000));
        CopyTransferRoutine(setup);
        area.CopyTo(program, 0);
        record.CopyTo(program.AsSpan(0x3000));
        var offset = 25 + record[16] * 5 + record[17] * 3;
        var primary = Word(record, 23);
        var secondary = Word(setup, 6);
        var choice = option - 5;
        var parameter = offset;
        if (choice >= 0 && choice < record[18])
        {
            parameter += choice * 4;
            secondary = Word(record, parameter);
        }
        RequireRoutine(primary, setup.Length);
        RequireRoutine(secondary, setup.Length);
        var resources = new ChipResources(cartridge, register);
        var shared = resources.NeedsBanks(selected, setup[(primary - 0xC000)..]);
        var mode = (byte)((register >> 8) & 0xA4);
        byte bank = 1;
        if (shared)
        {
            mode = (byte)(register >> 8);
            bank = (byte)register;
        }
        code.AddRange([0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20]);
        if (record[16] != 0 || record[17] != 0)
        {
            code.AddRange([0x2C, 2, 0x20, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0x85, 8,
                0xA9, 0x80, 0x85, 9, 0xA2, 36, 0xA0, 0, 0xB1, 8, 0x8D, 7, 0x20, 0xC8, 0xD0, 0xF8,
                0xE6, 9, 0xCA, 0xD0, 0xF3]);
        }
        code.AddRange([0xA2, (byte)(record.Length - 1), 0xBD, 0, 0xB0, 0x9D, 0, 5, 0xCA, 0x10, 0xF7,
            0xA2, 5, 0xBD, 0x0A, 0xB0, 0x9D, 0xC0, 1, 0xCA, 0x10, 0xF7]);
        var flag = option switch { 2 => (byte)0x5A, _ => (byte)0 };
        code.AddRange([0xA9, flag, 0x8D, 0xC5, 1, 0xA9, (byte)choice, 0x85, 2, 0xA9, (byte)offset, 0x85, 8]);
        RestoreHelpers(selected, bank, mode);
        Span<byte> launch = [0x8D, bank, mode, 0x6C, (byte)vector, (byte)(vector >> 8)];
        launch.CopyTo(program.AsSpan(0x3100));
        code.AddRange([0xA2, 5, 0xBD, 0, 0xB1, 0x9D, 0xEA, 1, 0xCA, 0x10, 0xF7, 0xA9, mode,
            0x8D, 0xAE, 1, 0x8D, 0xBB, 1, 0x20, (byte)primary, (byte)(primary >> 8)]);
        if (choice >= 0)
        {
            code.AddRange([0xA0, (byte)parameter, 0x20, (byte)secondary, (byte)(secondary >> 8)]);
        }
        code.AddRange([0xA2, 0x0F, 0xA9, 0, 0x95, 0, 0xCA, 0x10, 0xFB,
            0x78, 0xD8, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x8D, 0x15, 0x40, 0xA2, 0xFF, 0x9A, 0xE8,
            0x2C, 2, 0x20, 0x10, 0xFB, 0x2C, 2, 0x20, 0x10, 0xFB, 0x4C, 0xEA, 1]);
        code.CopyTo(program, 0x7000);
        if (shared)
        {
            var isolated = resources.Pack(program.AsSpan(0, 32768), selected);
            return new GameImage().Create(235, mapper.Vertical, isolated, [], 0xF000);
        }
        return new GameImage().Create(235, mapper.Vertical, program, [], 0xF000);
    }

    private void RestoreHelpers(ReadOnlySpan<byte> game, byte bank, byte mode)
    {
        ReadOnlySpan<byte> clear = [0x20, 0xD0, 1];
        ReadOnlySpan<byte> call = [0x20, 0xA0, 1];
        var aliases = UsesAliases(game);
        if (!aliases && game.IndexOf(clear) < 0 && game.IndexOf(call) < 0)
        {
            return;
        }
        var source = cartridge.ProgramRom.Span[..32768];
        for (var offset = 0; offset + 17 <= source.Length; offset++)
        {
            if (source[offset..] is not [0xA0, 32, 0xB9, _, >= 0x80, 0x99, 0x9F, 1,
                0xB9, _, >= 0x80, 0x99, 0xCF, 1, 0x88, 0xD0, 0xF1, ..])
            {
                continue;
            }
            var first = (Word(source, offset + 3) & 32767) + 1;
            var second = (Word(source, offset + 9) & 32767) + 1;
            if (first + 32 > source.Length || second + 32 > source.Length)
            {
                continue;
            }
            var block = program.AsSpan(0x3200, 64);
            source.Slice(first, 32).CopyTo(block);
            source.Slice(second, 32).CopyTo(block[32..]);
            block[13] = bank;
            block[14] = mode;
            block[26] = bank;
            block[27] = mode;
            code.AddRange([0xA0, 32, 0xB9, 0xFF, 0xB1, 0x99, 0x9F, 1,
                0xB9, 0x1F, 0xB2, 0x99, 0xCF, 1, 0x88, 0xD0, 0xF1]);
            byte[] copies = [0xA0, 0x30, 0xB9, 0x9F, 1, 0x99, 0x6F, 1, 0x99, 0x3F, 1, 0x99, 0x0F, 1,
                0x88, 0xD0, 0xF1];
            if (aliases && source.IndexOf(copies) >= 0)
            {
                code.AddRange(copies);
            }
            return;
        }
    }

    private bool UsesAliases(ReadOnlySpan<byte> game)
    {
        for (var index = 0; index + 3 <= game.Length; index++)
        {
            if (game[index..] is [0x20 or 0x4C, 0x10 or 0x16 or 0x40 or 0x46 or 0x70 or 0x76, 1, ..])
            {
                return true;
            }
        }
        return false;
    }

    private void CopyTransferRoutine(ReadOnlySpan<byte> setup)
    {
        var source = cartridge.ProgramRom.Span[..32768];
        for (var offset = 0; offset + 53 <= source.Length; offset++)
        {
            if (source[offset..] is [0xA0, 6, 0x20, _, >= 0x80, 0x2C, 2, 0x20, 0xA5, 0x15, 0x8D, 6, 0x20,
                0xA5, 0x14, 0x8D, 6, 0x20, ..] && source[offset + 52] == 0x60)
            {
                ReadOnlySpan<byte> call = [0x20, (byte)offset, (byte)((offset >> 8) | 0x80)];
                var fetch = Word(source, offset + 3) & 32767;
                if (setup.IndexOf(call) >= 0 && fetch + 32 <= source.Length && source[fetch + 31] == 0x60)
                {
                    source.Slice(fetch, 32).CopyTo(program.AsSpan(fetch));
                    source.Slice(offset, 53).CopyTo(program.AsSpan(offset));
                }
                return;
            }
        }
    }

    private void RequireRoutine(int address, int size)
    {
        if (address < 0xC000 || address >= 0xC000 + size)
        {
            throw new InvalidDataException("Initialization routine outside the chip setup area.");
        }
    }

    private ushort Word(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
}
