using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class Mmc3FrameSetup(NromCartridge game)
{
    public byte[] BeforeReset(byte? inherited = null)
    {
        if (inherited is 0)
        {
            return [];
        }
        if (InitialMode() is byte mode)
        {
            return [0xA9, inherited ?? mode, 0x8D, 0x17, 0x40];
        }
        return [];
    }

    public byte? InitialMode()
    {
        var enabled = false;
        var waiting = false;
        var previous = default(Instruction);
        foreach (var instruction in Startup(game.ResetVector))
        {
            if (instruction.Operation == Operation.ClearInterruptDisable)
            {
                enabled = true;
            }
            if (instruction.Operation == Operation.SetInterruptDisable)
            {
                enabled = false;
            }
            if (enabled && (instruction.Operation == Operation.JumpToSubroutine ||
                instruction is { Mode: AddressMode.Absolute, Operand: 0x2002 }))
            {
                waiting = true;
            }
            if (instruction is { Mode: AddressMode.Absolute, Operand: 0x4017 })
            {
                if (waiting && instruction.Operation == Operation.StoreAccumulatorAbsolute &&
                    previous is { Operation: Operation.LoadAccumulatorImmediate, Operand: 0x40 or 0xC0 } &&
                    HandlesMapperOnly())
                {
                    return (byte)previous.Operand;
                }
                break;
            }
            previous = instruction;
        }
        return null;
    }

    private bool HandlesMapperOnly()
    {
        var acknowledges = false;
        foreach (var instruction in Startup(game.IrqVector))
        {
            if (instruction is { Mode: AddressMode.Absolute, Operand: 0x4015 or 0x4017 })
            {
                return false;
            }
            if (instruction is { Operation: Operation.StoreAccumulatorAbsolute, Operand: 0xE000 })
            {
                acknowledges = true;
            }
            if (instruction.Operation == Operation.ReturnFromInterrupt)
            {
                return acknowledges;
            }
        }
        return false;
    }

    private IEnumerable<Instruction> Startup(ushort address)
    {
        var decoder = new InstructionDecoder(game);
        var end = address + 128;
        while (address >= 0x8000 && address < end)
        {
            var instruction = decoder.DecodeCopy(address, game.ProgramOffset(address), game.ProgramRom);
            if (instruction is null || instruction.Operation is Operation.Break or Operation.JumpAbsolute or
                Operation.JumpIndirect or Operation.ReturnFromSubroutine)
            {
                yield break;
            }
            yield return instruction;
            if (instruction.Operation == Operation.ReturnFromInterrupt)
            {
                yield break;
            }
            address = instruction.NextAddress;
        }
    }
}
