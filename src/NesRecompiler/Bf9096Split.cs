using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class Bf9096Split
{
    private const int GroupSize = 65536;

    public byte[][] Extract(ReadOnlySpan<byte> program, bool vertical, int wiring)
    {
        if (program.Length != GroupSize * 4)
        {
            throw new InvalidDataException("Expected four BF9096 groups.");
        }
        int? common = null;
        ReadOnlySpan<byte> setup = [];
        for (var offset = 3; offset + 6 <= program.Length; offset++)
        {
            if (program[offset] != 0x8D || program[offset + 2] is < 0x80 or > 0xBF)
            {
                continue;
            }
            if (program[offset + 3] == 0x6C && offset >= 19)
            {
                var games = IndirectEntries(program, offset, vertical, wiring);
                if (games.Length > 0)
                {
                    return games;
                }
            }
            if (program[offset - 3] != 0xAD || program[offset + 3] != 0x4C)
            {
                continue;
            }
            var target = BinaryPrimitives.ReadUInt16LittleEndian(program[(offset + 4)..]);
            if (target is < 0xC000 or > 0xFFF7 || !AllJump(program, target))
            {
                continue;
            }
            if (common is not null && common != target)
            {
                throw new InvalidDataException("Conflicting BF9096 entries.");
            }
            common = target;
            if (program[..offset] is [.., 0xA2, _, 0x8E, var high, var page, 0x8E, var low, var otherPage,
                0xAD, var slot, var slotPage] && high == low + 1 && low == slot + 1 &&
                page < 8 && page == otherPage && page == slotPage)
            {
                setup = program.Slice(offset - 11, 8);
            }
        }
        if (common is null)
        {
            throw new InvalidDataException("Cannot identify the BF9096 game entries.");
        }
        var result = new byte[4][];
        for (var group = 0; group < result.Length; group++)
        {
            result[group] = Game(program.Slice(group * GroupSize, GroupSize), vertical, common.Value, setup);
        }
        return result;
    }

    private byte[] Game(ReadOnlySpan<byte> program, bool vertical, int target, ReadOnlySpan<byte> setup)
    {
        if (setup.IsEmpty)
        {
            return new GameImage().Create(71, vertical, program, [], target);
        }
        var reset = BinaryPrimitives.ReadUInt16LittleEndian(program[^4..]);
        var end = reset + 5 + setup.Length + 3;
        if (reset < 0xC000 || end > 0xFFFA || target >= reset && target < end ||
            program[reset..] is not [0x78, 0xD8, 0xA2, 0xFF, 0x9A, ..])
        {
            throw new InvalidDataException("Cannot replace the BF9096 menu startup safely.");
        }
        var game = new GameImage().Create(71, vertical, program, []);
        var launch = game.AsSpan(16 + reset + 5);
        setup.CopyTo(launch);
        launch[setup.Length] = 0x4C;
        BinaryPrimitives.WriteUInt16LittleEndian(launch[(setup.Length + 1)..], (ushort)target);
        return game;
    }

    private bool AllJump(ReadOnlySpan<byte> program, int target)
    {
        for (var group = 0; group < 4; group++)
        {
            var start = group * GroupSize + target;
            if (program[start] != 0x4C || program[start + 2] < 0xC0)
            {
                return false;
            }
        }
        return true;
    }

    private byte[][] IndirectEntries(ReadOnlySpan<byte> program, int offset, bool vertical, int wiring)
    {
        var preceding = program[..offset];
        if (preceding is not [.., 0x0A, 0xA8, 0xB1, var entries, 0x85, var high, 0xC8, 0xB1, var same,
            0x85, var low, 0xAC, _, _, 0xB1, var groups] || same != entries || high != low + 1 ||
            program[offset + 4] != low || program[offset + 5] != 0)
        {
            return [];
        }
        var start = offset & ~0x3FFF;
        var selectors = FindPointer(preceding[start..], groups);
        var targets = FindPointer(preceding[start..], entries);
        if (selectors is < 0 or > 0x3FFC || targets is < 0 or > 0x3FF8)
        {
            return [];
        }
        var choices = program.Slice(start + selectors, 4);
        var addresses = program.Slice(start + targets, 8);
        if (wiring == 0 && FollowsResetStubs(program, choices, addresses, 1) &&
            !FollowsResetStubs(program, choices, addresses, 0))
        {
            wiring = 1;
        }
        ReadOnlySpan<byte> setup = [];
        if (offset >= 35 && preceding[..^16] is [.., 0xA9, _, 0x8D, var first, var page, 0xA9, _, 0x8D, var second,
            var again, 0xAD, _, _, 0x8D, var slotAddress, var slotPage, 0xAD, var slotRead, var readPage] &&
            first == slotAddress + 1 && second == first + 1 && slotAddress == slotRead &&
            page < 8 && page == again && page == slotPage && page == readPage)
        {
            setup = preceding.Slice(offset - 35, 10);
        }
        var result = new byte[4][];
        var seen = new HashSet<int>();
        for (var slot = 0; slot < result.Length; slot++)
        {
            var group = Group(choices[slot], wiring);
            var entry = BinaryPrimitives.ReadUInt16BigEndian(addresses[(slot * 2)..]);
            if (entry < 0xC000 || !seen.Add(group))
            {
                return [];
            }
            result[slot] = Game(program.Slice(group * GroupSize, GroupSize), vertical, entry, setup);
        }
        return result;
    }

    private int Group(byte selector, int wiring) => wiring switch
    {
        1 => ((selector >> 4) & 1) | ((selector >> 2) & 2),
        _ => (selector >> 3) & 3
    };

    private bool FollowsResetStubs(ReadOnlySpan<byte> program, ReadOnlySpan<byte> choices,
        ReadOnlySpan<byte> addresses, int wiring)
    {
        ReadOnlySpan<byte> reset = [0xA9, 0, 0x8D, 0, 0x90, 0x6C, 0xFC, 0xFF];
        for (var slot = 0; slot < choices.Length; slot++)
        {
            var group = Group(choices[slot], wiring);
            var target = BinaryPrimitives.ReadUInt16BigEndian(addresses[(slot * 2)..]);
            if (group != 0 && !program.Slice(group * GroupSize, target).EndsWith(reset))
            {
                return false;
            }
        }
        return true;
    }

    private int FindPointer(ReadOnlySpan<byte> code, byte pointer)
    {
        for (var index = code.Length - 8; index >= Math.Max(0, code.Length - 96); index--)
        {
            if (code[index..] is [0xA9, var low, 0x85, var first, 0xA9, var high, 0x85, var second, ..] &&
                first == pointer && second == pointer + 1 && high is >= 0x80 and < 0xC0)
            {
                return low | ((high & 0x3F) << 8);
            }
        }
        return -1;
    }
}
