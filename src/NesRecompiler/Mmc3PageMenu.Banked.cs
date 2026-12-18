using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class Mmc3PageMenu
{
    private ReadOnlySpan<byte> BankedMenu()
    {
        var program = cartridge.ProgramRom.Span;
        var window = program.Slice(Group - 8192, 8192);
        for (var index = 0; index + 8 <= window.Length; index++)
        {
            var code = window[index..];
            if (code is not [0xA9, var upper, 0x8D, 1, 0x80, 0x4C, _, >= 0xE0, ..])
            {
                continue;
            }
            var target = Word(code[6..]) - 0xE000;
            if (window[target..] is not [0xA9, 6, 0x8D, 0, 0x80, 0xA9, var lower, 0x8D, 1, 0x80, ..])
            {
                continue;
            }
            for (var offset = target + 10; offset + 35 <= window.Length; offset++)
            {
                var load = window[offset..];
                if (load is not [0xA2, 0, 0xBD, 0, >= 0xA0 and <= 0xBC and var source, ..] ||
                    !CopiesPages(load[2..], source, 4))
                {
                    continue;
                }
                var mapper = new MappedGame(cartridge).CreateMapper();
                SetBank(mapper, 7, upper);
                SetBank(mapper, 6, lower);
                var menu = new byte[1280];
                program.Slice(mapper.ProgramOffset((ushort)(source << 8)), 1024).CopyTo(menu);
                program.Slice(mapper.ProgramOffset((ushort)(load[28] << 8)), 256).CopyTo(menu.AsSpan(1024));
                return menu;
            }
        }
        return GraphicsMenu(program[..Group]);
    }

    private ReadOnlySpan<byte> GraphicsMenu(ReadOnlySpan<byte> program)
    {
        ReadOnlySpan<byte> transfer = [0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, 0, 0xC8, 0xD0, 0xF8];
        for (var index = 0; index + 28 <= program.Length; index++)
        {
            var code = program[index..];
            if (code is not [0xA9, 0, 0x8D, 0, 0x80, 0xA9, var bank, 0x8D, 1, 0x80,
                0xA9, 1, 0x8D, 0, 0x80, 0xA9, _, 0x8D, 1, 0x80,
                0xA9, 0, 0x85, 0, 0xA9, 3, 0x85, 1, ..] ||
                code[..Math.Min(code.Length, 80)].IndexOf(transfer) < 0)
            {
                continue;
            }
            var mapper = new MappedGame(cartridge).CreateMapper();
            SetBank(mapper, 0, bank);
            if (cartridge.MapperNumber is 205 or 432)
            {
                ReadOnlySpan<byte> address = [0xA9, 12, 0x8D, 6, 0x20, 0xA0, 0, 0x8C, 6, 0x20];
                if (code[..Math.Min(80, code.Length)].IndexOf(address) < 0)
                {
                    continue;
                }
                SetBank(mapper, 1, code[16]);
                return cartridge.CharacterRom.Span.Slice(mapper.CharacterOffset(0xC00), 1024);
            }
            return cartridge.CharacterRom.Span.Slice(mapper.CharacterOffset(0), 1024);
        }
        return [];
    }

    private byte[] BankedBlock(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        if (code is [0xA9, var block, 0x8D, var port, 0x68, ..])
        {
            mapper.WriteLow((ushort)(0x6800 | port), block);
            return code[5..] switch
            {
                [0x4C, _, >= 0x80, ..] => new Mmc3Game(cartridge).Extract(mapper, Word(code[6..])),
                [0x6C, >= 0xE0 and < 0xFF, 0xFF, ..] =>
                    new Mmc3Game(cartridge).Extract(mapper, null, Word(code[6..])),
                _ => []
            };
        }
        if (cartridge.MapperNumber != 348 || menu.Length != 1280 ||
            code is not [0xA9, < 4 and var slot, 0x4C, var service, 0x9F, ..])
        {
            return [];
        }
        var page = menu[1024..];
        var launch = page[service..];
        if (launch is not [0x48, 0x0A, 0x0A, 0x20, var patterns, 0x9F, 0xA9, <= 1 and var mirror, 0x8D, 0, 0xA0,
            0x68, 0x4C, var select, 3, ..] || page[patterns..] is not [0x0A, 0x0A, 0x4C, var shift, 0x9F, ..] ||
            page[shift..] is not [0x0A, 0xA2, 0, 0x8E, 0, 0x80, 0x8D, 1, 0x80, ..] ||
            menu[select..] is not [0x0A, 0x0A, 0xA2, 6, 0x8E, 0, 0x80, 0x8D, 1, 0x80, 9, 1, 0xE8, 0x8E, 0, 0x80,
                0x8D, 1, 0x80, 0xA9, var last, 0x8D, var address, 0x68, 0x6C, 0xFC, 0xFF, ..] ||
            (last & 12) != 12)
        {
            return [];
        }
        for (byte register = 0; register < 6; register++)
        {
            var pattern = register switch
            {
                < 2 => register * 2,
                _ => register + 2
            };
            SetBank(mapper, register, (byte)((slot << 5) + pattern));
        }
        SetBank(mapper, 6, (byte)(slot << 2));
        SetBank(mapper, 7, (byte)((slot << 2) + 1));
        mapper.Write(0xA000, mirror, 0);
        mapper.WriteLow((ushort)(0x6800 | address), last);
        return new MappedGame(cartridge).Extract(mapper);
    }

    private void SetBank(CartridgeMapper mapper, byte register, byte bank)
    {
        mapper.Write(0x8000, register, 0);
        mapper.Write(0x8001, bank, 1);
    }

    private ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
