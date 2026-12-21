using System.Security.Cryptography;
using NesRecompiler.Runtime;

namespace NesRecompiler.Splitting;

internal sealed record CapturedGame(byte[] Image, int VectorBank, ushort Entry, string Identity);

internal sealed class HandoffImage(NromCartridge parent, MenuHandoff handoff, IReadOnlySet<ushort> lowPorts)
{
    private readonly List<byte> setup = [];
    private CartridgeMapper Mapper => handoff.Mapper;
    private ushort Entry => handoff.Cpu.ProgramCounter;

    public CapturedGame Cut()
    {
        if (Mapper.SingleScreen is not null || Mapper.NamePage(0) is not null || !Mapper.MapsProgram(Entry))
        {
            throw new InvalidDataException("Unsupported nametable or program window.");
        }
        var game = Banked() ?? Fixed();
        var identity = Convert.ToHexString(SHA256.HashData(game));
        var image = handoff.Start(game, setup);
        _ = NromCartridge.FromINes(image);
        return new CapturedGame(image, handoff.VectorBank, Entry, identity);
    }

    private byte[]? Banked()
    {
        var state = new MenuCheckpoint(Mapper);
        try
        {
            if (Mapper is Mmc3 controller)
            {
                return Mmc3Group(state, controller);
            }
            var game = handoff.UsesCharacterRam switch
            {
                true => LowerBanks(state),
                false => CharacterBanks(state)
            };
            if (game is not null)
            {
                return game;
            }
            state.Restore();
            return new MapperWindow(parent, handoff).Replay(state, setup);
        }
        finally
        {
            state.Restore();
        }
    }

    private byte[]? LowerBanks(MenuCheckpoint state)
    {
        var upper = Mapper.ProgramOffset(0xC000);
        var lower = Mapper.ProgramOffset(0x8000);
        var pages = new HashSet<int>();
        for (var value = 0; value < 16; value++)
        {
            Mapper.Write(0xC000, (byte)value, value * 4);
            if (Mapper.ProgramOffset(0xC000) != upper)
            {
                return null;
            }
            pages.Add(Mapper.ProgramOffset(0x8000));
        }
        if (pages.Count < 4 || !int.IsPow2(pages.Count) || pages.Max() != upper ||
            pages.Min() + (pages.Count - 1) * 16384 != upper || !pages.Contains(lower))
        {
            return null;
        }
        var start = pages.Min();
        for (var index = 0; index < pages.Count; index++)
        {
            Mapper.Write(0xC000, (byte)index, 100 + index * 4);
            if (Mapper.ProgramOffset(0x8000) != start + index * 16384)
            {
                return null;
            }
        }
        state.Restore();
        var fullWindow = true;
        for (var index = 0; index < pages.Count; index++)
        {
            Mapper.Write(0x8000, (byte)index, 200 + index * 4);
            if (Mapper.ProgramOffset(0x8000) != start + index * 16384 || Mapper.ProgramOffset(0xC000) != upper)
            {
                fullWindow = false;
                break;
            }
        }
        state.Restore();
        if (lower != start)
        {
            setup.AddRange([0xA9, (byte)((lower - start) / 16384), 0x8D, 0, 0xC0]);
        }
        var program = parent.ProgramRom.Span.Slice(start, pages.Count * 16384);
        if (fullWindow)
        {
            return new GameImage().Create(2, Mapper.Vertical, program, [], Entry, 1);
        }
        return new GameImage().Create(71, Mapper.Vertical, program, [], Entry);
    }

    private byte[]? CharacterBanks(MenuCheckpoint state)
    {
        foreach (var port in lowPorts)
        {
            Mapper.WriteLow(port, 0);
            var graphics = Mapper.CharacterOffset(0);
            Mapper.WriteLow(port, 1);
            if (graphics != Mapper.CharacterOffset(0))
            {
                throw new InvalidDataException("Unbounded graphics selection through a low register.");
            }
            state.Restore();
        }
        var pages = new int[256];
        var selected = Mapper.CharacterOffset(0);
        var lower = Mapper.ProgramOffset(0x8000);
        var upper = Mapper.ProgramOffset(0xC000);
        var vertical = Mapper.Vertical;
        for (var value = 0; value < pages.Length; value++)
        {
            Mapper.Write(0x8000, (byte)value, value * 4);
            if (Mapper.ProgramOffset(0x8000) != lower || Mapper.ProgramOffset(0xC000) != upper ||
                Mapper.Vertical != vertical)
            {
                return null;
            }
            pages[value] = Mapper.CharacterOffset(0);
            if (Mapper.CharacterOffset(8191) != pages[value] + 8191)
            {
                return null;
            }
        }
        var count = pages.Distinct().Count();
        if (count == 1)
        {
            return null;
        }
        var start = pages.Min();
        if (!int.IsPow2(count) || !pages.Contains(selected) ||
            pages.Where((offset, index) => offset != start + index % count * 8192).Any())
        {
            throw new InvalidDataException("Cannot reproduce the graphics bank order.");
        }
        state.Restore();
        if (selected != start)
        {
            setup.AddRange([0xA9, (byte)((selected - start) / 8192), 0x8D, 0, 0x80]);
        }
        var program = new MappedGame(parent).Program(Mapper);
        var characters = parent.CharacterRom.Span.Slice(start, count * 8192);
        return new GameImage().Create(3, vertical, program, characters, Entry, 1);
    }

    private byte[] Mmc3Group(MenuCheckpoint state, Mmc3 controller)
    {
        Mapper.Write(0x8000, 6, 0);
        Mapper.Write(0x8001, 0, 4);
        var start = Mapper.ProgramOffset(0x8000);
        Mapper.Write(0x8001, 255, 8);
        var end = Mapper.ProgramOffset(0x9FFF) + 1;
        if (end - start <= 8192 || !int.IsPow2(end - start) || end > parent.ProgramRom.Length ||
            Mapper.ProgramOffset(0xFFFF) != end - 1 || end - start == parent.ProgramRom.Length)
        {
            throw new InvalidDataException("No independent MMC3 program group.");
        }
        var program = parent.ProgramRom.Span[start..end];
        var characters = ReadOnlySpan<byte>.Empty;
        var graphicStart = 0;
        if (!handoff.UsesCharacterRam)
        {
            Mapper.Write(0x8000, 2, 12);
            Mapper.Write(0x8001, 0, 16);
            graphicStart = Mapper.CharacterOffset(0x1000);
            Mapper.Write(0x8001, 255, 20);
            var graphicEnd = Mapper.CharacterOffset(0x13FF) + 1;
            var size = graphicEnd - graphicStart;
            if (size < 8192 || !int.IsPow2(size) || graphicEnd > parent.CharacterRom.Length)
            {
                throw new InvalidDataException("Nonlinear MMC3 graphics group.");
            }
            characters = parent.CharacterRom.Span[graphicStart..graphicEnd];
        }
        state.Restore();
        var game = new GameImage().Create(4, Mapper.Vertical, program, characters, Entry);
        var cartridge = NromCartridge.FromINes(game);
        var child = (Mmc3)CartridgeMapper.Create(cartridge)!;
        setup.AddRange(new Mmc3FrameSetup(cartridge).BeforeReset(handoff.FrameCounterMode));
        for (var index = 0; index < controller.BankRegisters.Length; index++)
        {
            if (child.BankRegisters[index] == controller.BankRegisters[index])
            {
                continue;
            }
            SetRegister(child, 0x8000, (byte)index);
            SetRegister(child, 0x8001, controller.BankRegisters[index]);
        }
        if (child.BankSelection != controller.BankSelection)
        {
            SetRegister(child, 0x8000, controller.BankSelection);
        }
        if (!controller.Vertical)
        {
            SetRegister(child, 0xA000, 1);
        }
        for (var address = 0x8000; address < 0x10000; address += 8192)
        {
            if (child.ProgramOffset((ushort)address) + start != Mapper.ProgramOffset((ushort)address))
            {
                throw new InvalidDataException("Cannot reproduce the selected MMC3 program banks.");
            }
        }
        for (var address = 0; address < 8192; address += 1024)
        {
            if (child.CharacterOffset(address) + graphicStart != Mapper.CharacterOffset(address))
            {
                throw new InvalidDataException("Cannot reproduce the selected MMC3 graphics banks.");
            }
        }
        return game;
    }

    private void SetRegister(CartridgeMapper child, ushort address, byte value)
    {
        child.Write(address, value, setup.Count);
        setup.AddRange([0xA9, value, 0x8D, (byte)address, (byte)(address >> 8)]);
    }

    private byte[] Fixed()
    {
        var program = new MappedGame(parent).Program(Mapper);
        if (handoff.Switched)
        {
            throw new InvalidDataException("Game writes to unresolved banks.");
        }
        ReadOnlySpan<byte> characters = handoff.Characters;
        if (handoff.UsesCharacterRam && (!handoff.LoadedPatterns || !characters.ContainsAnyExcept((byte)0)))
        {
            characters = [];
        }
        return new GameImage().Create(0, Mapper.Vertical, program, characters, Entry);
    }
}
