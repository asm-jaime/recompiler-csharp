using NesRecompiler.Runtime;

namespace NesRecompiler.Splitting;

internal sealed class MapperWindow(NromCartridge parent, MenuHandoff handoff)
{
    private CartridgeMapper Mapper => handoff.Mapper;

    public byte[]? Replay(MenuCheckpoint state, List<byte> setup)
    {
        var launch = handoff.LaunchRegisters;
        if (launch.Count is 0 or > MenuHandoff.RegisterLimit || handoff.BootWrites.Count > MenuHandoff.RegisterLimit)
        {
            return null;
        }
        var selection = launch.LastOrDefault(write => write.Address >= 0x8000);
        if (selection.Address == 0)
        {
            return null;
        }
        var start = Mapper.ProgramOffset(0x8000);
        var size = 0;
        var graphics = 0;
        var count = 0;
        if (handoff.UsesCharacterRam)
        {
            if (!ProgramGroup(out start, out size))
            {
                return null;
            }
        }
        else
        {
            var upper = Mapper.ProgramOffset(0xC000);
            if (upper != start && upper != start + 16384)
            {
                return null;
            }
            size = upper - start + 16384;
            if (!GraphicsGroup(state, selection.Address, out graphics, out count))
            {
                return null;
            }
        }
        state.Restore();
        var image = new GameImage().Create(parent.MapperNumber, Mapper.Vertical,
            parent.ProgramRom.Span.Slice(start, size), parent.CharacterRom.Span.Slice(graphics, count),
            handoff.Cpu.ProgramCounter, parent.Submapper);
        var game = NromCartridge.FromINes(image);
        var child = new MappedGame(game).CreateMapper();
        var needsCopy = handoff.LoadedPatterns && handoff.Characters.AsSpan().ContainsAnyExcept((byte)0);
        foreach (var write in launch)
        {
            Apply(child, write);
            setup.AddRange([0xA9, write.Value, 0x8D, (byte)write.Address, (byte)(write.Address >> 8)]);
            if (needsCopy && CopyPatterns(game, child, setup))
            {
                needsCopy = false;
            }
        }
        if (needsCopy)
        {
            throw new InvalidDataException("Launcher graphics unavailable in the selected program group.");
        }
        foreach (var write in launch)
        {
            if (write.Address < 0x6000 && Mapper.ReadLow(write.Address) != child.ReadLow(write.Address))
            {
                throw new InvalidDataException("Menu register did not survive startup.");
            }
        }
        Verify(child, start, graphics);
        foreach (var write in handoff.BootWrites)
        {
            Apply(Mapper, write);
            Apply(child, write);
            Verify(child, start, graphics);
        }
        return image;
    }

    private bool CopyPatterns(NromCartridge game, CartridgeMapper child, List<byte> setup)
    {
        var reset = game.ProgramOffset(0xFFFC);
        for (var page = 0x8000; page < 0x10000; page += 8192)
        {
            var address = (ushort)page;
            var offset = child.ProgramOffset(address);
            if (!child.MapsProgram(address) || reset >= offset && reset < offset + 8192 ||
                !game.ProgramRom.Span.Slice(offset, 8192).SequenceEqual(handoff.Characters))
            {
                continue;
            }
            setup.AddRange([0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0x85, 0, 0xA9, (byte)(page >> 8), 0x85, 1,
                0xA0, 0, 0xA2, 32, 0xB1, 0, 0x8D, 7, 0x20, 0xC8, 0xD0, 0xF8, 0xE6, 1, 0xCA, 0xD0, 0xF3,
                0xA9, 0, 0x85, 1]);
            return true;
        }
        return false;
    }

    private bool ProgramGroup(out int start, out int size)
    {
        var upper = Mapper.ProgramOffset(0xC000);
        var lower = Mapper.ProgramOffset(0x8000);
        start = upper;
        size = 0;
        var pages = new HashSet<int>();
        for (var index = 0; index < 16; index++)
        {
            var port = (ushort)(0xC000 + index);
            Mapper.Write(port, 0, index * 8);
            var offset = Mapper.ProgramOffset(0x8000);
            if (Mapper.ProgramOffset(0xC000) != upper)
            {
                return false;
            }
            Mapper.Write(port, 255, index * 8 + 4);
            if (Mapper.ProgramOffset(0x8000) != offset || Mapper.ProgramOffset(0xC000) != upper)
            {
                return false;
            }
            pages.Add(offset);
            if (index == 0)
            {
                start = offset;
            }
            if (offset != start + index % pages.Count * 16384)
            {
                return false;
            }
        }
        size = pages.Count * 16384;
        return pages.Count >= 4 && int.IsPow2(pages.Count) && pages.Contains(lower) &&
            start + size == upper + 16384 && size < parent.ProgramRom.Length;
    }

    private bool GraphicsGroup(MenuCheckpoint state, ushort port, out int start, out int size)
    {
        start = Mapper.CharacterOffset(0);
        size = 8192;
        var lower = Mapper.ProgramOffset(0x8000);
        var upper = Mapper.ProgramOffset(0xC000);
        if (GraphicsBank(state, port, lower, upper) != start)
        {
            return false;
        }
        var mask = 0;
        for (var line = 1; line < parent.CharacterRom.Length / 8192; line *= 2)
        {
            if (GraphicsBank(state, (ushort)(port ^ line), lower, upper) != (start ^ (line * 8192)))
            {
                break;
            }
            mask |= line;
        }
        if (mask == 0)
        {
            return false;
        }
        state.Restore();
        var program = new MappedGame(parent).Program(Mapper);
        var image = new GameImage().Create(0, Mapper.Vertical, program, [], handoff.Cpu.ProgramCounter);
        var stores = new SwitchableGraphics(parent).ProgramStores(NromCartridge.FromINes(image));
        var addresses = stores.Where(address => (address & ~mask) == (port & ~mask))
            .Concat(handoff.BootWrites.Select(write => write.Address));
        foreach (var address in addresses.Where(address => address >= 0x8000).Distinct())
        {
            var bank = GraphicsBank(state, address, lower, upper);
            if (bank < 0)
            {
                continue;
            }
            while (bank / size != start / size)
            {
                size *= 2;
            }
        }
        start -= start % size;
        return start + size <= parent.CharacterRom.Length &&
            (size > 8192 || handoff.Switched || handoff.LaunchRegisters.Any(write => write.Address < 0x6000));
    }

    private int GraphicsBank(MenuCheckpoint state, ushort port, int lower, int upper)
    {
        state.Restore();
        Mapper.Write(port, 0, 0);
        var offset = Mapper.CharacterOffset(0);
        if (Mapper.ProgramOffset(0x8000) != lower || Mapper.ProgramOffset(0xC000) != upper)
        {
            return -1;
        }
        Mapper.Write(port, 255, 4);
        if (Mapper.ProgramOffset(0x8000) != lower || Mapper.ProgramOffset(0xC000) != upper ||
            !Mapper.MapsProgram(0x8000) || !Mapper.MapsProgram(0xC000) ||
            Mapper.CharacterOffset(0) != offset || Mapper.CharacterOffset(8191) != offset + 8191)
        {
            return -1;
        }
        return offset;
    }

    private void Apply(CartridgeMapper mapper, BusAccess write)
    {
        if (write.Address >= 0x8000)
        {
            mapper.Write(write.Address, write.Value, write.Cycle);
        }
        else
        {
            mapper.WriteLow(write.Address, write.Value);
        }
    }

    private void Verify(CartridgeMapper child, int start, int graphics)
    {
        if (child.Vertical != Mapper.Vertical || child.SingleScreen != Mapper.SingleScreen)
        {
            throw new InvalidDataException("Menu register replay changed mirroring.");
        }
        for (var page = 0x8000; page < 0x10000; page += 8192)
        {
            var address = (ushort)page;
            if (!Mapper.MapsProgram(address) || !child.MapsProgram(address) ||
                child.ProgramOffset(address) + start != Mapper.ProgramOffset(address))
            {
                throw new InvalidDataException("Program write outside the extracted window.");
            }
        }
        for (var address = 0; address < 8192; address += 1024)
        {
            if (child.CharacterOffset(address) + graphics != Mapper.CharacterOffset(address))
            {
                throw new InvalidDataException("Graphics write outside the extracted window.");
            }
        }
    }
}
