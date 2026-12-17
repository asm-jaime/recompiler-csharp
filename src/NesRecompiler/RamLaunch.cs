using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class RamLaunch
{
    public byte[] WithStartup(byte[] game, ReadOnlySpan<byte> code)
    {
        if (code.Length is 0 or > 512 || (game[6] & 4) != 0)
        {
            throw new InvalidDataException("Invalid cartridge startup code.");
        }
        var image = new byte[game.Length + 512];
        game.AsSpan(0, 16).CopyTo(image);
        image[6] |= 4;
        if ((image[7] & 12) == 8 && image[10] == 0)
        {
            image[10] = 7;
        }
        game.AsSpan(16).CopyTo(image.AsSpan(528));
        code.CopyTo(image.AsSpan(16));
        var reset = NromCartridge.FromINes(game).ProgramOffset(0xFFFC);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(528 + reset), 0x7000);
        return image;
    }

    public byte[] Prepare(byte[] game, ReadOnlySpan<byte> menu)
    {
        var program = game.AsSpan(16, game[4] * 16384);
        for (var offset = 0; offset + 13 <= menu.Length; offset++)
        {
            var loop = menu.Slice(offset, 13);
            if (loop is not [0xA0, 0, 0xB9, _, >= 0x80, 0x99, var low, < 8, 0xC8, 0xC0, > 0, 0x90, 0xF5])
            {
                continue;
            }
            var source = BinaryPrimitives.ReadUInt16LittleEndian(loop[3..]) & 0x3FFF;
            var length = loop[10];
            var destination = BinaryPrimitives.ReadUInt16LittleEndian(loop[6..]);
            ReadOnlySpan<byte> call = [0x20, low, loop[7]];
            if (source + length > menu.Length || destination + length > 2048 ||
                menu[source + length - 1] != 0x60 || program.IndexOf(call) < 0 || !Calls(game, destination))
            {
                continue;
            }
            var trainer = new byte[16 + length].AsSpan();
            loop.CopyTo(trainer);
            BinaryPrimitives.WriteUInt16LittleEndian(trainer[3..], 0x7010);
            trainer[13] = 0x4C;
            program.Slice(program.Length - 4, 2).CopyTo(trainer[14..]);
            menu.Slice(source, length).CopyTo(trainer[16..]);
            return WithStartup(game, trainer);
        }
        return game;
    }

    private bool Calls(byte[] game, ushort destination)
    {
        var cartridge = NromCartridge.FromINes(game);
        var code = new InstructionDecoder(cartridge).DecodeNromCandidates().ToDictionary(item => item.Address);
        var pending = new Stack<ushort>([cartridge.ResetVector, cartridge.NmiVector, cartridge.IrqVector]);
        foreach (var instruction in code.Values)
        {
            if (instruction.Operation is Operation.JumpAbsolute or Operation.JumpToSubroutine)
            {
                pending.Push(instruction.Operand);
            }
        }
        var visited = new HashSet<ushort>();
        while (pending.TryPop(out var address))
        {
            if (!visited.Add(address) || !code.TryGetValue(address, out var instruction))
            {
                continue;
            }
            if (instruction.Operation == Operation.JumpToSubroutine && instruction.Operand == destination)
            {
                return true;
            }
            if (instruction.Mode == AddressMode.Relative)
            {
                pending.Push((ushort)(instruction.NextAddress + (sbyte)instruction.Operand));
            }
            if (instruction.Operation is not (Operation.Break or Operation.JumpAbsolute or Operation.JumpIndirect or
                Operation.ReturnFromSubroutine or Operation.ReturnFromInterrupt))
            {
                pending.Push(instruction.NextAddress);
            }
        }
        return false;
    }
}
