using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class ProgramTableSplit(NromCartridge cartridge)
{
    private const int BankSize = 32768;
    private int Banks => cartridge.ProgramRom.Length / BankSize;
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;
    private ReadOnlySpan<byte> Menu => Program[..BankSize];
    private bool Vertical => cartridge.VerticalMirroring;

    public byte[][] Extract()
    {
        if (Program.Length % BankSize != 0)
        {
            return [];
        }
        var keyboard = new KeyboardLaunch(cartridge);
        var shortcuts = keyboard.Extract();
        if (shortcuts.Length > 0 || keyboard.HasSelection)
        {
            return shortcuts;
        }
        if (Banks >= 4 && (Banks & (Banks - 1)) == 0)
        {
            var pair = Paired();
            if (pair.Length != 0)
            {
                return pair;
            }
        }
        if (cartridge.MapperNumber == 241)
        {
            var shared = SharedWindow();
            if (shared.Length != 0)
            {
                return shared;
            }
            var directory = StudyDirectory();
            if (directory.Length != 0)
            {
                return directory;
            }
            var portable = PortablePrograms();
            if (portable.Length != 0)
            {
                return portable;
            }
            var games = BankHandlers();
            if (games.Length > 0)
            {
                return games;
            }
            var study = StudyPrograms();
            if (study.Length > 0)
            {
                return study;
            }
            var applications = CursorApplications();
            if (applications.Length > 0)
            {
                return applications;
            }
            return new CopiedApplications(cartridge).Extract();
        }
        if (cartridge.MapperNumber == 178)
        {
            return WaixingPrograms();
        }
        return [];
    }

    private byte[][] Paired()
    {
        var boundary = Program.Length / 2;
        var lower = Program[..boundary];
        var upper = Program[boundary..];
        var entry = Word(Menu[0x7FFC..]);
        var second = Word(upper[0x7FFC..]);
        var mapper = cartridge.MapperNumber;
        if (mapper == 241 && entry == 0x8000 && second is >= 0x8000 and < 0xFFFA &&
            HasLevelTable() && UsesOtherSwitch(upper, second))
        {
            return [new GameImage().Create(mapper, Vertical, lower, []),
                new GameImage().Create(mapper, Vertical, upper, [])];
        }
        if (entry < 0x8000 || Word(Menu[0x7FFE..]) != 0x8000 ||
            Menu[(entry & 32767)..] is not [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
                0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, var destination, 0xC8, 0xD0, 0xF7, 0x4C, 0, var jump, ..] ||
            destination != jump || destination >= 8)
        {
            return [];
        }
        var offset = Word(Menu[((entry & 32767) + 13)..]) & 32767;
        var transfer = Menu[offset..];
        if (transfer is not [0xA9, 0, 0x8D, 0, 0x48, 0xA9, var bank, 0xA8, ..] || bank != Banks / 2 ||
            transfer[8..] is not ([0x48, 0xEA, 0xEA, 0x29, 3, 0x0A, 0x8D, 1, 0x48, 0x68, 0x4A, 0x4A,
                0x8D, 2, 0x48, 0x4C, 0, 0x80, ..] or [0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA,
                0xEA, 0xEA, 0xEA, 0xEA, 0x8D, 0, 0x80, 0x4C, 0, 0x80, ..]) ||
            upper is not [0x78, 0xD8, 0xA2, 255, 0x9A, 0x20, _, >= 0x80, 0xA9, 0, 0x85, _, 0xEA,
                0x4C, _, >= 0x80, ..])
        {
            return [];
        }
        var start = Word(upper[14..]) & 32767;
        if (upper[start..] is not [0xA2, 0, 0xBD, _, _, 0x9D, 0, var page, 0xE8, 0xD0, 0xF7, 0x4C, 0,
            var target, 0xA9, var choice, 0x20, var low, var high, 0x4C, 0, 0x80, ..] || page != target ||
            Word(upper[(start + 3)..]) != start + 0x800E || choice < bank || choice >= Banks)
        {
            return [];
        }
        var selection = (choice - bank) * BankSize;
        var routine = upper.Slice(selection, BankSize);
        if (routine is not [0x20, _, >= 0x80, 0x20, _, >= 0x80, 0x20, _, >= 0x80, 0x4C, _, >= 0x80, ..])
        {
            return [];
        }
        var next = Word(routine[10..]) & 32767;
        ReadOnlySpan<byte> resume = [0xA9, bank, 0x20, low, high, 0x4C, 16, 0x80];
        if (routine.Slice(next, Math.Min(128, routine.Length - next)).IndexOf(resume) < 0)
        {
            return [];
        }
        var game = upper.ToArray();
        game.AsSpan(selection + 6, 3).Fill(0xEA);
        return [new GameImage().Create(mapper, Vertical, lower, [], 0x8000),
            new GameImage().Create(mapper, Vertical, game, [], 0x8000)];
    }

    private bool HasLevelTable()
    {
        for (var offset = 0; offset + 11 <= Menu.Length; offset++)
        {
            if (Menu[offset..] is [0xA4, _, 0xB9, _, >= 0x80, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF, ..])
            {
                return true;
            }
        }
        return false;
    }

    private bool UsesOtherSwitch(ReadOnlySpan<byte> group, int entry)
    {
        var code = group[(entry & 32767)..BankSize];
        if (code is not [0xA9, 0, 0x8D, 0, 0x48, 0x8D, 1, 0x48, 0x8D, 2, 0x48, 0x8D, 3, 0x48,
            0xA2, 0, 0xBD, _, >= 0x80, 0x9D, _, < 8, 0xE8, 0xC9 or 0xE0, _, 0xD0, 0xF5, 0x4C, _, >= 0x80, ..])
        {
            return false;
        }
        var address = Word(code[17..]) & 32767;
        return group[address..BankSize] is [9, var mask, 0x8D, 0, 0x80, 0x60, ..] &&
            (mask & (Banks - 1)) == Banks / 2;
    }

    private byte[][] BankHandlers()
    {
        for (var offset = 0; offset + 16 <= Menu.Length; offset++)
        {
            var code = Menu[offset..];
            if (code is [0x0A, 0xAA, 0xBD, _, >= 0x80, 0x85, var low, 0xE8, 0xBD, _, >= 0x80,
                0x85, var high, 0x6C, var pointer, 0, ..] && high == low + 1 && pointer == low &&
                Word(code[3..]) == Word(code[9..]))
            {
                var games = OrderedHandlers(Word(code[3..]) & 32767);
                if (games.Length > 1)
                {
                    return games;
                }
            }
        }
        return [];
    }

    private byte[][] OrderedHandlers(int table)
    {
        var banks = new List<byte>();
        var end = Math.Min(table + 256, Menu.Length);
        while (table + 2 <= end)
        {
            var action = Word(Menu[table..]) - 0x8000;
            if (action <= table || Menu[action..] is not [0xA9, > 0, 0x85, var variable, 0x4C, _, >= 0x80, ..])
            {
                return [];
            }
            end = Math.Min(end, action);
            var bank = Menu[action + 1];
            var address = Word(Menu[(action + 5)..]) & 32767;
            var code = Menu[address..];
            if (bank >= Banks || code is not [0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, var page, 0xC8, 0xC0, >= 8,
                0x90, 0xF5, 0x4C, 0, var jump, 0xA5, var slot, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF, ..] ||
                page != jump || page >= 8 || slot != variable || Word(code[3..]) != address + 0x8010)
            {
                return [];
            }
            banks.Add(bank);
            table += 2;
        }
        if (table != end || banks.Distinct().Count() < 2)
        {
            return [];
        }
        return banks.Distinct().Select(bank => new GameImage().Create(0, Vertical,
            Program.Slice(bank * BankSize, BankSize), [])).ToArray();
    }

    private int Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
