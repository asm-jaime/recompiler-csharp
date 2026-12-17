using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class MappedGame(NromCartridge cartridge)
{
    public CartridgeMapper CreateMapper() => CartridgeMapper.Create(cartridge)
        ?? throw new InvalidDataException("This game selection requires a banked cartridge.");

    public byte[][] Launch(IReadOnlyList<(ushort Address, byte Value, ushort Entry)> records,
        ReadOnlySpan<byte> menu = default)
    {
        var games = new List<byte[]>();
        foreach (var (address, value, entry) in records)
        {
            if (address < 0x8000)
            {
                throw new InvalidDataException("Invalid game bank register.");
            }
            var mapper = CreateMapper();
            mapper.Write(address, value, 0);
            var game = new RamLaunch().Prepare(Extract(mapper, entry), menu);
            if (!games.Any(previous => previous.AsSpan().SequenceEqual(game)))
            {
                games.Add(game);
            }
        }
        if (games.Count < 2)
        {
            throw new InvalidDataException("Expected multiple independent games.");
        }
        return games.ToArray();
    }

    public ReadOnlySpan<byte> Program(CartridgeMapper mapper)
    {
        var lower = mapper.ProgramOffset(0x8000);
        var upper = mapper.ProgramOffset(0xC000);
        if (!mapper.MapsProgram(0x8000) || !mapper.MapsProgram(0xC000) ||
            lower % 16384 != 0 || upper % 16384 != 0 ||
            mapper.ProgramOffset(0xBFFF) != lower + 16383 || mapper.ProgramOffset(0xFFFF) != upper + 16383)
        {
            throw new InvalidDataException("Game selection does not map two linear PRG windows.");
        }
        var program = cartridge.ProgramRom.Span;
        var selected = program.Slice(lower, 16384);
        if (upper != lower)
        {
            var pair = new byte[32768];
            selected.CopyTo(pair);
            program.Slice(upper, 16384).CopyTo(pair.AsSpan(16384));
            selected = pair;
        }
        return selected;
    }

    public byte[] Extract(CartridgeMapper mapper, int? entry = null, int characterPages = 1)
    {
        var selected = Program(mapper);
        var characters = cartridge.CharacterRom.Span;
        if (!characters.IsEmpty)
        {
            var start = mapper.CharacterOffset(0);
            var size = characterPages * 8192;
            if (start % size != 0 || start + size > characters.Length || mapper.CharacterOffset(8191) != start + 8191)
            {
                throw new InvalidDataException("Game selection does not map an aligned CHR group.");
            }
            characters = characters.Slice(start, size);
        }
        if (characterPages > 1)
        {
            return new GameImage().Create(3, mapper.Vertical, selected, characters, entry, 1);
        }
        return new GameImage().Create(0, mapper.Vertical, selected, characters, entry);
    }
}
