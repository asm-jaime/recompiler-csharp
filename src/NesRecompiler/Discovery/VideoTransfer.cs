using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed partial class CopyDiscovery
{
    public IEnumerable<Instruction> VideoOperations()
    {
        foreach (var opcode in new byte[] { 0xA9, 0xA2, 0xA0, 0xA5, 0xAD, 0x8D, 0x8E, 0x8C, 0x60 })
        {
            yield return decoder.DecodeCopy(0, 0, new byte[] { opcode, 0, 0 })!;
        }
    }

    private CopiedRoutine? InternalVideoFill(RecompiledMachine machine, ushort start)
    {
        var ram = machine.InternalRamFrom(start);
        var end = 0;
        while (ram[end..] is [0x8D, 0x07, 0x20, ..])
        {
            end += 3;
        }
        if (end < 6 || ram[end..] is not [0x60, ..])
        {
            return null;
        }
        return DecodeTransfer(start, "RAM", ram[..(end + 1)]);
    }

    private CopiedRoutine? CartridgeTransfer(RecompiledMachine machine, ushort start)
    {
        var ram = machine.VideoBytesFrom(start);
        if (ram is [0xA9, _, 0x8D, 0x06, 0x20, 0xA9, _, 0x8D, 0x06, 0x20, ..])
        {
            if (ram[10..] is [0xAD, ..])
            {
                return BufferTransfer(start, ram);
            }
            return RegisterFill(start, ram);
        }
        if (ram is [0xA5, _, 0x8D, 0x06, 0x20, 0xA5, _, 0x8D, 0x06, 0x20, ..])
        {
            return BufferTransfer(start, ram);
        }
        var end = 0;
        while (ram[end..] is [0xA9, _, 0x8D, 0x07, 0x20, ..])
        {
            end += 5;
        }
        if (end < 10 || end == ram.Length || ram[end] != 0x60)
        {
            return null;
        }
        return VideoTransfer(DecodeTransfer(start, "WRAM", ram[..(end + 1)]));
    }

    private CopiedRoutine? RegisterFill(ushort start, ReadOnlySpan<byte> ram)
    {
        var end = 10;
        var stores = 0;
        while (end < ram.Length)
        {
            switch (ram[end..])
            {
                case [0xA9 or 0xA2 or 0xA0, _, ..]:
                    end += 2;
                    break;
                case [0x8D or 0x8E or 0x8C, 0x07, 0x20, ..]:
                    end += 3;
                    stores++;
                    break;
                case [0x60, ..] when stores >= 2:
                    return DecodeTransfer(start, "WRAM", ram[..(end + 1)]);
                default:
                    return null;
            }
        }
        return null;
    }

    private CopiedRoutine? BufferTransfer(ushort start, ReadOnlySpan<byte> ram)
    {
        var end = 0;
        do
        {
            end += 10;
            var data = end;
            while (ram[end..] is [0xAD, _, >= 0x60 and < 0x80, 0x8D, 0x07, 0x20, ..])
            {
                end += 6;
            }
            if (end - data < 12)
            {
                return null;
            }
        }
        while (ram[end..] is [0xA9, _, 0x8D, 0x06, 0x20, 0xA9, _, 0x8D, 0x06, 0x20, ..]);
        if (ram[end..] is not [0x60, ..])
        {
            return null;
        }
        return DecodeTransfer(start, "WRAM", ram[..(end + 1)]);
    }

    private CopiedRoutine DecodeTransfer(ushort start, string region, ReadOnlySpan<byte> transfer)
    {
        var bytes = transfer.ToArray();
        var instructions = new Dictionary<ushort, Instruction>();
        for (var index = 0; index < bytes.Length;)
        {
            var address = (ushort)(start + index);
            var instruction = decoder.DecodeCopy(address, index, bytes)!;
            instructions.Add(address, instruction);
            index = instruction.NextAddress - start;
        }
        return new CopiedRoutine(start, region, bytes, instructions, videoLoads: []);
    }

    private CopiedRoutine VideoTransfer(CopiedRoutine routine)
    {
        var loads = new List<ushort>();
        var dataWrites = 0;
        var pc = routine.Start;
        while (routine.Instructions.TryGetValue(pc, out var load) &&
            load.Operation == Operation.LoadAccumulatorImmediate &&
            routine.Instructions.TryGetValue(load.NextAddress, out var store) &&
            store.Operation == Operation.StoreAccumulatorAbsolute &&
            store.Operand is Ports.PpuControl or Ports.PpuAddress or Ports.PpuData)
        {
            if (store.Operand == Ports.PpuData)
            {
                dataWrites++;
            }
            if (store.Operand != Ports.PpuControl)
            {
                loads.Add(pc);
            }
            pc = store.NextAddress;
        }
        if (dataWrites < 2)
        {
            return routine;
        }
        foreach (var patch in routine.Patches)
        {
            if (patch.Original.Operation == Operation.JumpAbsolute &&
                patch.Original.NextAddress == routine.Start + routine.Bytes.Length)
            {
                continue;
            }
            if (!loads.Contains(patch.Original.Address))
            {
                return routine;
            }
        }
        return new CopiedRoutine(routine.Start, routine.Region, routine.Bytes, routine.Instructions,
            routine.Patches, loads.ToArray());
    }
}
