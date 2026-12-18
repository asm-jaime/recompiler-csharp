using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class IndirectStoreLaunch(NromCartridge cartridge, int availableGraphics, int brokenPage)
{
    public byte[]? Extract(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> record)
    {
        if (record is not [0xA9, var low, 0x85, var pointer, 0xA9, >= 0x80, 0x85, var next, 0xA9, _,
            0x8D, _, < 8, 0xA9, var value, 0x4C, _, >= 0x80] || (byte)(pointer + 1) != next)
        {
            throw new InvalidDataException("Invalid indirect bank selection.");
        }
        var address = (ushort)(low | record[5] << 8);
        var entry = BinaryPrimitives.ReadUInt16LittleEndian(record[16..]);
        var offset = entry - 0x8000;
        ReadOnlySpan<byte> store = [0xA0, 0, 0x91, pointer];
        if (offset + store.Length > menu.Length || !menu[offset..].StartsWith(store))
        {
            throw new InvalidDataException("Missing bank switch in menu.");
        }
        var mapped = new MappedGame(cartridge);
        var mapper = mapped.CreateMapper();
        mapper.Write(address, value, 0);
        if (mapper.CharacterOffset(0) + 8192 > availableGraphics ||
            mapper.ProgramOffset(0x8000) / 32768 == brokenPage || mapper.ProgramOffset(0xC000) / 32768 == brokenPage)
        {
            return null;
        }
        var game = mapped.Extract(mapper, entry);
        var program = game.AsSpan(16, game[4] * 16384);
        if (!program[offset..].StartsWith(store))
        {
            throw new InvalidDataException("Missing bank switch in game.");
        }
        var vertical = mapper.Vertical;
        var characters = new SwitchableGraphics(cartridge, availableGraphics).Extract(mapper, program);
        if (characters.Length == 0)
        {
            return null;
        }
        var child = new GameImage().Create(cartridge.MapperNumber, vertical, program, characters, entry);
        return new RamLaunch().WithStartup(child, record);
    }
}
