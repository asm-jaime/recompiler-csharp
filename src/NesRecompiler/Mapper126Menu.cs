using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class Mapper126Menu(NromCartridge cartridge)
{
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var offset = mapped.CreateMapper().ProgramOffset(0xE000);
        var menu = cartridge.ProgramRom.Span.Slice(offset, 8192);
        var choices = new PagedHandlerDirectory(menu.Length).Read(menu, true);
        var games = new List<byte[]>();
        var visited = new HashSet<(int, byte)>();
        foreach (var choice in choices)
        {
            if (!visited.Add((choice.Address, choice.Argument)))
            {
                continue;
            }
            var game = Launch(menu, choice);
            if (game.Length == 0)
            {
                return [];
            }
            if (!games.Any(previous => previous.AsSpan().SequenceEqual(game)))
            {
                games.Add(game);
            }
        }
        if (games.Count < 2)
        {
            return [];
        }
        return games.ToArray();
    }

    private byte[] Launch(ReadOnlySpan<byte> menu, PagedHandlerDirectory.Selection choice)
    {
        var code = menu.Slice(choice.Address, Math.Min(208, menu.Length - choice.Address));
        for (var offset = 0; offset + 23 <= code.Length; offset++)
        {
            if (code[offset..] is not [0xA9, var bank, 0x20, _, >= 0xE0, 0xA9, var group, 0x8D, 0, 0x60,
                0xA9, var graphics, 0x8D, 2, 0x60, 0xA9, 0x91 or 0x93, 0x8D, 3, 0x60, ..])
            {
                continue;
            }
            var helper = Word(code[(offset + 3)..]) & 8191;
            if (menu[helper..] is not [0xA2, 6, 0x8E, 0, 0x80, 0x8D, 1, 0x80, 0xE8, 0x8E, 0, 0x80,
                9, 1, 0x8D, 1, 0x80, 0x60, ..])
            {
                return [];
            }
            var before = code[..offset];
            var after = code[(offset + 20)..];
            var mapper = mapped.CreateMapper();
            mapper.Write(0x8000, 6, 0);
            mapper.Write(0x8001, bank, 1);
            mapper.Write(0x8000, 7, 2);
            mapper.Write(0x8001, (byte)(bank | 1), 3);
            mapper.WriteLow(0x6000, group);
            mapper.WriteLow(0x6002, graphics);
            mapper.WriteLow(0x6003, code[offset + 16]);
            if (before is [.., 0xA9, <= 1 and var mirror, 0x8D, 0, 0xA0])
            {
                mapper.Write(0xA000, mirror, 4);
                before = before[..^5];
            }
            if (after is [0xA9, <= 1 and var finalMirror, 0x8D, 0, 0xA0, ..])
            {
                mapper.Write(0xA000, finalMirror, 5);
                after = after[5..];
            }
            var setup = new List<byte>();
            if (before.Length != 0)
            {
                if (before.IndexOf((ReadOnlySpan<byte>)[0xF3, 4]) >= 0)
                {
                    setup.AddRange([0xA9, choice.Argument, 0x8D, 0xF3, 4]);
                }
                setup.AddRange(before);
            }
            if (after is [0xA2, 0xFF, 0x9A, ..])
            {
                setup.AddRange(after[..3]);
                after = after[3..];
            }
            int? entry = null;
            if (after is [0x4C, _, >= 0x80, ..])
            {
                entry = Word(after[1..]);
            }
            else if (after is not [0x6C, 0xFC, 0xFF, ..])
            {
                return [];
            }
            var image = mapped.Extract(mapper, entry);
            if (image[4] == 2 && UsesGraphicsRegister(image.AsSpan(16, 32768)))
            {
                var reset = NromCartridge.FromINes(image).ResetVector;
                var patterns = cartridge.CharacterRom.Span.Slice(mapper.CharacterOffset(0) & ~32767, 32768);
                image = new GameImage().Create(126, mapper.Vertical, image.AsSpan(16, 32768), patterns, reset);
                var mirroring = mapper.Vertical switch { true => 0, false => 1 };
                setup.AddRange([0xA9, graphics, 0x8D, 2, 0x60, 0xA9, 0x93, 0x8D, 3, 0x60,
                    0xA9, (byte)mirroring, 0x8D, 0, 0xA0]);
            }
            if (setup.Count == 0)
            {
                return image;
            }
            var address = NromCartridge.FromINes(image).ResetVector;
            return new RamLaunch().WithStartup(image, [.. setup, 0x4C, (byte)address, (byte)(address >> 8)]);
        }
        return [];
    }

    private bool UsesGraphicsRegister(ReadOnlySpan<byte> program)
    {
        if (cartridge.CharacterRom.Length % 32768 != 0)
        {
            return false;
        }
        for (var index = 0; index + 5 <= program.Length; index++)
        {
            if (program[index..] is [0xA9, _, 0x8D, 2, 0x60, ..] or
                [0xBD or 0xB9, _, >= 0x80, 0x8D, 2, 0x60, ..])
            {
                return true;
            }
        }
        return false;
    }

    private ushort Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
