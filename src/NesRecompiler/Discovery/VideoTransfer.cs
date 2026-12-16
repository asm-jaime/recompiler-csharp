using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed partial class CopyDiscovery
{
    private CopiedRoutine? CartridgeTransfer(RecompiledMachine machine, ushort start)
    {
        var ram = machine.VideoBytesFrom(start);
        var end = 0;
        while (ram[end..] is [0xA9, _, 0x8D, 0x07, 0x20, ..])
        {
            end += 5;
        }
        if (end < 10 || end == ram.Length || ram[end] != 0x60)
        {
            return null;
        }
        var bytes = ram[..(end + 1)].ToArray();
        var instructions = new Dictionary<ushort, Instruction>();
        for (var index = 0; index < bytes.Length;)
        {
            var address = (ushort)(start + index);
            var instruction = decoder.DecodeCopy(address, index, bytes)!;
            instructions.Add(address, instruction);
            index = instruction.NextAddress - start;
        }
        return VideoTransfer(new CopiedRoutine(start, "WRAM", bytes, instructions));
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
