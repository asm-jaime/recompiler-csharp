using NesRecompiler.Runtime;

namespace NesRecompiler.Decoding;

public enum Operation
{
    AddWithCarry,
    And,
    BranchIfCarryClear,
    BranchIfCarrySet,
    BranchIfEqual,
    BranchIfNegative,
    BranchIfNotEqual,
    BranchIfOverflowClear,
    BranchIfOverflowSet,
    BranchIfPositive,
    Break,
    ClearCarry,
    ClearDecimal,
    ClearInterruptDisable,
    ClearOverflow,
    CompareAccumulator,
    CompareX,
    CompareY,
    Decrement,
    DecrementX,
    DecrementY,
    ExclusiveOr,
    Increment,
    IncrementX,
    IncrementY,
    JumpAbsolute,
    JumpIndirect,
    JumpToSubroutine,
    LoadAccumulator,
    LoadAccumulatorAbsolute,
    LoadAccumulatorImmediate,
    LoadX,
    LoadXImmediate,
    LoadY,
    NoOperation,
    Or,
    PullAccumulator,
    PullStatus,
    PushAccumulator,
    PushStatus,
    ReturnFromInterrupt,
    ReturnFromSubroutine,
    RotateLeft,
    RotateRight,
    SetCarry,
    SetDecimal,
    SetInterruptDisable,
    ShiftLeft,
    ShiftRight,
    StoreAccumulator,
    StoreAccumulatorAbsolute,
    StoreAccumulatorZeroPage,
    StoreX,
    StoreY,
    SubtractWithCarry,
    TestBits,
    TransferAccumulatorToX,
    TransferAccumulatorToY,
    TransferStackPointerToX,
    TransferXToAccumulator,
    TransferXToStackPointer,
    TransferYToAccumulator,
    AndCarry,
    AndRotateRight,
    AndShiftRight,
    DecrementCompare,
    Discard,
    IncrementSubtract,
    LoadAccumulatorAndX,
    LoadMaskedStack,
    RotateLeftAnd,
    RotateRightAdd,
    ShiftLeftOr,
    ShiftRightExclusiveOr,
    StoreAccumulatorAndX,
    StoreHighAccumulatorAndX,
    StoreHighStack,
    StoreHighX,
    StoreHighY,
    SubtractFromAccumulatorAndX,
    UnstableAndX,
    UnstableLoad
}

public enum AddressMode
{
    Absolute,
    AbsoluteX,
    AbsoluteY,
    Accumulator,
    Immediate,
    Implied,
    IndexedIndirect,
    Indirect,
    IndirectIndexed,
    Relative,
    ZeroPage,
    ZeroPageX,
    ZeroPageY
}

public readonly record struct CodeLocation(ushort Address, int ProgramOffset, int? OperandOffset, int? HighOffset);

public sealed record Instruction(CodeLocation Location, Operation Operation, ushort Operand,
    byte Opcode, AddressMode Mode)
{
    public ushort Address => Location.Address;
    public int ProgramOffset => Location.ProgramOffset;
    public int? OperandOffset => Location.OperandOffset;
    public int? HighOffset => Location.HighOffset;
    public ushort NextAddress => Location switch
    {
        { HighOffset: not null } => (ushort)(Address + 3),
        { OperandOffset: not null } => (ushort)(Address + 2),
        _ => (ushort)(Address + 1)
    };
}

internal sealed class InstructionDecoder(NromCartridge cartridge)
{
    public Instruction Decode(ushort address)
    {
        return DecodeAt(address, cartridge.ProgramOffset(address), null)
            ?? throw new NotSupportedException($"Unsupported opcode ${cartridge.Read(address):X2} at CPU ${address:X4}.");
    }

    public IReadOnlyList<Instruction> DecodeNromCandidates()
    {
        var candidates = new List<Instruction>();
        for (var pc = 0x8000; pc <= 0xFFFF; pc++)
        {
            var address = (ushort)pc;
            if (DecodeAt(address, cartridge.ProgramOffset(address), null) is { } instruction)
            {
                candidates.Add(instruction);
            }
        }
        return candidates;
    }

    public IReadOnlyList<Instruction> DecodeBanks()
    {
        var candidates = new List<Instruction>();
        for (var offset = 0; offset < cartridge.ProgramRom.Length; offset++)
        {
            var address = (ushort)(offset & 8191);
            var instruction = DecodeAt(address, offset, 0);
            if (instruction is null)
            {
                continue;
            }
            candidates.Add(instruction);
            if (instruction.NextAddress > 8192)
            {
                for (var nextBank = 8192; nextBank < cartridge.ProgramRom.Length; nextBank += 8192)
                {
                    candidates.Add(DecodeAt(address, offset, nextBank)!);
                }
            }
        }
        return candidates;
    }

    internal Instruction? DecodeCopy(ushort address, int offset, ReadOnlyMemory<byte> source) =>
        DecodeAt(address, offset, null, source);

    private Instruction? DecodeAt(ushort address, int offset, int? nextBank, ReadOnlyMemory<byte>? copy = null)
    {
        var bytes = (copy ?? cartridge.ProgramRom).Span;
        var opcode = bytes[offset];
        (Operation Operation, AddressMode Mode)? decoded = opcode switch
        {
            0x00 => (Operation.Break, AddressMode.Implied),
            0x01 => (Operation.Or, AddressMode.IndexedIndirect),
            0x03 => (Operation.ShiftLeftOr, AddressMode.IndexedIndirect),
            0x04 => (Operation.Discard, AddressMode.ZeroPage),
            0x05 => (Operation.Or, AddressMode.ZeroPage),
            0x06 => (Operation.ShiftLeft, AddressMode.ZeroPage),
            0x07 => (Operation.ShiftLeftOr, AddressMode.ZeroPage),
            0x08 => (Operation.PushStatus, AddressMode.Implied),
            0x09 => (Operation.Or, AddressMode.Immediate),
            0x0A => (Operation.ShiftLeft, AddressMode.Accumulator),
            0x0B => (Operation.AndCarry, AddressMode.Immediate),
            0x0C => (Operation.Discard, AddressMode.Absolute),
            0x0D => (Operation.Or, AddressMode.Absolute),
            0x0E => (Operation.ShiftLeft, AddressMode.Absolute),
            0x0F => (Operation.ShiftLeftOr, AddressMode.Absolute),
            0x10 => (Operation.BranchIfPositive, AddressMode.Relative),
            0x11 => (Operation.Or, AddressMode.IndirectIndexed),
            0x13 => (Operation.ShiftLeftOr, AddressMode.IndirectIndexed),
            0x14 => (Operation.Discard, AddressMode.ZeroPageX),
            0x15 => (Operation.Or, AddressMode.ZeroPageX),
            0x16 => (Operation.ShiftLeft, AddressMode.ZeroPageX),
            0x17 => (Operation.ShiftLeftOr, AddressMode.ZeroPageX),
            0x18 => (Operation.ClearCarry, AddressMode.Implied),
            0x19 => (Operation.Or, AddressMode.AbsoluteY),
            0x1A => (Operation.Discard, AddressMode.Implied),
            0x1B => (Operation.ShiftLeftOr, AddressMode.AbsoluteY),
            0x1C => (Operation.Discard, AddressMode.AbsoluteX),
            0x1D => (Operation.Or, AddressMode.AbsoluteX),
            0x1E => (Operation.ShiftLeft, AddressMode.AbsoluteX),
            0x1F => (Operation.ShiftLeftOr, AddressMode.AbsoluteX),
            0x20 => (Operation.JumpToSubroutine, AddressMode.Absolute),
            0x21 => (Operation.And, AddressMode.IndexedIndirect),
            0x23 => (Operation.RotateLeftAnd, AddressMode.IndexedIndirect),
            0x24 => (Operation.TestBits, AddressMode.ZeroPage),
            0x25 => (Operation.And, AddressMode.ZeroPage),
            0x26 => (Operation.RotateLeft, AddressMode.ZeroPage),
            0x27 => (Operation.RotateLeftAnd, AddressMode.ZeroPage),
            0x28 => (Operation.PullStatus, AddressMode.Implied),
            0x29 => (Operation.And, AddressMode.Immediate),
            0x2A => (Operation.RotateLeft, AddressMode.Accumulator),
            0x2B => (Operation.AndCarry, AddressMode.Immediate),
            0x2C => (Operation.TestBits, AddressMode.Absolute),
            0x2D => (Operation.And, AddressMode.Absolute),
            0x2E => (Operation.RotateLeft, AddressMode.Absolute),
            0x2F => (Operation.RotateLeftAnd, AddressMode.Absolute),
            0x30 => (Operation.BranchIfNegative, AddressMode.Relative),
            0x31 => (Operation.And, AddressMode.IndirectIndexed),
            0x33 => (Operation.RotateLeftAnd, AddressMode.IndirectIndexed),
            0x34 => (Operation.Discard, AddressMode.ZeroPageX),
            0x35 => (Operation.And, AddressMode.ZeroPageX),
            0x36 => (Operation.RotateLeft, AddressMode.ZeroPageX),
            0x37 => (Operation.RotateLeftAnd, AddressMode.ZeroPageX),
            0x38 => (Operation.SetCarry, AddressMode.Implied),
            0x39 => (Operation.And, AddressMode.AbsoluteY),
            0x3A => (Operation.Discard, AddressMode.Implied),
            0x3B => (Operation.RotateLeftAnd, AddressMode.AbsoluteY),
            0x3C => (Operation.Discard, AddressMode.AbsoluteX),
            0x3D => (Operation.And, AddressMode.AbsoluteX),
            0x3E => (Operation.RotateLeft, AddressMode.AbsoluteX),
            0x3F => (Operation.RotateLeftAnd, AddressMode.AbsoluteX),
            0x40 => (Operation.ReturnFromInterrupt, AddressMode.Implied),
            0x41 => (Operation.ExclusiveOr, AddressMode.IndexedIndirect),
            0x43 => (Operation.ShiftRightExclusiveOr, AddressMode.IndexedIndirect),
            0x44 => (Operation.Discard, AddressMode.ZeroPage),
            0x45 => (Operation.ExclusiveOr, AddressMode.ZeroPage),
            0x46 => (Operation.ShiftRight, AddressMode.ZeroPage),
            0x47 => (Operation.ShiftRightExclusiveOr, AddressMode.ZeroPage),
            0x48 => (Operation.PushAccumulator, AddressMode.Implied),
            0x49 => (Operation.ExclusiveOr, AddressMode.Immediate),
            0x4A => (Operation.ShiftRight, AddressMode.Accumulator),
            0x4B => (Operation.AndShiftRight, AddressMode.Immediate),
            0x4C => (Operation.JumpAbsolute, AddressMode.Absolute),
            0x4D => (Operation.ExclusiveOr, AddressMode.Absolute),
            0x4E => (Operation.ShiftRight, AddressMode.Absolute),
            0x4F => (Operation.ShiftRightExclusiveOr, AddressMode.Absolute),
            0x50 => (Operation.BranchIfOverflowClear, AddressMode.Relative),
            0x51 => (Operation.ExclusiveOr, AddressMode.IndirectIndexed),
            0x53 => (Operation.ShiftRightExclusiveOr, AddressMode.IndirectIndexed),
            0x54 => (Operation.Discard, AddressMode.ZeroPageX),
            0x55 => (Operation.ExclusiveOr, AddressMode.ZeroPageX),
            0x56 => (Operation.ShiftRight, AddressMode.ZeroPageX),
            0x57 => (Operation.ShiftRightExclusiveOr, AddressMode.ZeroPageX),
            0x58 => (Operation.ClearInterruptDisable, AddressMode.Implied),
            0x59 => (Operation.ExclusiveOr, AddressMode.AbsoluteY),
            0x5A => (Operation.Discard, AddressMode.Implied),
            0x5B => (Operation.ShiftRightExclusiveOr, AddressMode.AbsoluteY),
            0x5C => (Operation.Discard, AddressMode.AbsoluteX),
            0x5D => (Operation.ExclusiveOr, AddressMode.AbsoluteX),
            0x5E => (Operation.ShiftRight, AddressMode.AbsoluteX),
            0x5F => (Operation.ShiftRightExclusiveOr, AddressMode.AbsoluteX),
            0x60 => (Operation.ReturnFromSubroutine, AddressMode.Implied),
            0x61 => (Operation.AddWithCarry, AddressMode.IndexedIndirect),
            0x63 => (Operation.RotateRightAdd, AddressMode.IndexedIndirect),
            0x64 => (Operation.Discard, AddressMode.ZeroPage),
            0x65 => (Operation.AddWithCarry, AddressMode.ZeroPage),
            0x66 => (Operation.RotateRight, AddressMode.ZeroPage),
            0x67 => (Operation.RotateRightAdd, AddressMode.ZeroPage),
            0x68 => (Operation.PullAccumulator, AddressMode.Implied),
            0x69 => (Operation.AddWithCarry, AddressMode.Immediate),
            0x6A => (Operation.RotateRight, AddressMode.Accumulator),
            0x6B => (Operation.AndRotateRight, AddressMode.Immediate),
            0x6C => (Operation.JumpIndirect, AddressMode.Indirect),
            0x6D => (Operation.AddWithCarry, AddressMode.Absolute),
            0x6E => (Operation.RotateRight, AddressMode.Absolute),
            0x6F => (Operation.RotateRightAdd, AddressMode.Absolute),
            0x70 => (Operation.BranchIfOverflowSet, AddressMode.Relative),
            0x71 => (Operation.AddWithCarry, AddressMode.IndirectIndexed),
            0x73 => (Operation.RotateRightAdd, AddressMode.IndirectIndexed),
            0x74 => (Operation.Discard, AddressMode.ZeroPageX),
            0x75 => (Operation.AddWithCarry, AddressMode.ZeroPageX),
            0x76 => (Operation.RotateRight, AddressMode.ZeroPageX),
            0x77 => (Operation.RotateRightAdd, AddressMode.ZeroPageX),
            0x78 => (Operation.SetInterruptDisable, AddressMode.Implied),
            0x79 => (Operation.AddWithCarry, AddressMode.AbsoluteY),
            0x7A => (Operation.Discard, AddressMode.Implied),
            0x7B => (Operation.RotateRightAdd, AddressMode.AbsoluteY),
            0x7C => (Operation.Discard, AddressMode.AbsoluteX),
            0x7D => (Operation.AddWithCarry, AddressMode.AbsoluteX),
            0x7E => (Operation.RotateRight, AddressMode.AbsoluteX),
            0x7F => (Operation.RotateRightAdd, AddressMode.AbsoluteX),
            0x80 => (Operation.Discard, AddressMode.Immediate),
            0x81 => (Operation.StoreAccumulator, AddressMode.IndexedIndirect),
            0x82 => (Operation.Discard, AddressMode.Immediate),
            0x83 => (Operation.StoreAccumulatorAndX, AddressMode.IndexedIndirect),
            0x84 => (Operation.StoreY, AddressMode.ZeroPage),
            0x85 => (Operation.StoreAccumulatorZeroPage, AddressMode.ZeroPage),
            0x86 => (Operation.StoreX, AddressMode.ZeroPage),
            0x87 => (Operation.StoreAccumulatorAndX, AddressMode.ZeroPage),
            0x88 => (Operation.DecrementY, AddressMode.Implied),
            0x89 => (Operation.Discard, AddressMode.Immediate),
            0x8A => (Operation.TransferXToAccumulator, AddressMode.Implied),
            0x8B => (Operation.UnstableAndX, AddressMode.Immediate),
            0x8C => (Operation.StoreY, AddressMode.Absolute),
            0x8D => (Operation.StoreAccumulatorAbsolute, AddressMode.Absolute),
            0x8E => (Operation.StoreX, AddressMode.Absolute),
            0x8F => (Operation.StoreAccumulatorAndX, AddressMode.Absolute),
            0x90 => (Operation.BranchIfCarryClear, AddressMode.Relative),
            0x91 => (Operation.StoreAccumulator, AddressMode.IndirectIndexed),
            0x93 => (Operation.StoreHighAccumulatorAndX, AddressMode.IndirectIndexed),
            0x94 => (Operation.StoreY, AddressMode.ZeroPageX),
            0x95 => (Operation.StoreAccumulator, AddressMode.ZeroPageX),
            0x96 => (Operation.StoreX, AddressMode.ZeroPageY),
            0x97 => (Operation.StoreAccumulatorAndX, AddressMode.ZeroPageY),
            0x98 => (Operation.TransferYToAccumulator, AddressMode.Implied),
            0x99 => (Operation.StoreAccumulator, AddressMode.AbsoluteY),
            0x9A => (Operation.TransferXToStackPointer, AddressMode.Implied),
            0x9B => (Operation.StoreHighStack, AddressMode.AbsoluteY),
            0x9C => (Operation.StoreHighY, AddressMode.AbsoluteX),
            0x9D => (Operation.StoreAccumulator, AddressMode.AbsoluteX),
            0x9E => (Operation.StoreHighX, AddressMode.AbsoluteY),
            0x9F => (Operation.StoreHighAccumulatorAndX, AddressMode.AbsoluteY),
            0xA0 => (Operation.LoadY, AddressMode.Immediate),
            0xA1 => (Operation.LoadAccumulator, AddressMode.IndexedIndirect),
            0xA2 => (Operation.LoadXImmediate, AddressMode.Immediate),
            0xA3 => (Operation.LoadAccumulatorAndX, AddressMode.IndexedIndirect),
            0xA4 => (Operation.LoadY, AddressMode.ZeroPage),
            0xA5 => (Operation.LoadAccumulator, AddressMode.ZeroPage),
            0xA6 => (Operation.LoadX, AddressMode.ZeroPage),
            0xA7 => (Operation.LoadAccumulatorAndX, AddressMode.ZeroPage),
            0xA8 => (Operation.TransferAccumulatorToY, AddressMode.Implied),
            0xA9 => (Operation.LoadAccumulatorImmediate, AddressMode.Immediate),
            0xAA => (Operation.TransferAccumulatorToX, AddressMode.Implied),
            0xAB => (Operation.UnstableLoad, AddressMode.Immediate),
            0xAC => (Operation.LoadY, AddressMode.Absolute),
            0xAD => (Operation.LoadAccumulatorAbsolute, AddressMode.Absolute),
            0xAE => (Operation.LoadX, AddressMode.Absolute),
            0xAF => (Operation.LoadAccumulatorAndX, AddressMode.Absolute),
            0xB0 => (Operation.BranchIfCarrySet, AddressMode.Relative),
            0xB1 => (Operation.LoadAccumulator, AddressMode.IndirectIndexed),
            0xB3 => (Operation.LoadAccumulatorAndX, AddressMode.IndirectIndexed),
            0xB4 => (Operation.LoadY, AddressMode.ZeroPageX),
            0xB5 => (Operation.LoadAccumulator, AddressMode.ZeroPageX),
            0xB6 => (Operation.LoadX, AddressMode.ZeroPageY),
            0xB7 => (Operation.LoadAccumulatorAndX, AddressMode.ZeroPageY),
            0xB8 => (Operation.ClearOverflow, AddressMode.Implied),
            0xB9 => (Operation.LoadAccumulator, AddressMode.AbsoluteY),
            0xBA => (Operation.TransferStackPointerToX, AddressMode.Implied),
            0xBB => (Operation.LoadMaskedStack, AddressMode.AbsoluteY),
            0xBC => (Operation.LoadY, AddressMode.AbsoluteX),
            0xBD => (Operation.LoadAccumulator, AddressMode.AbsoluteX),
            0xBE => (Operation.LoadX, AddressMode.AbsoluteY),
            0xBF => (Operation.LoadAccumulatorAndX, AddressMode.AbsoluteY),
            0xC0 => (Operation.CompareY, AddressMode.Immediate),
            0xC1 => (Operation.CompareAccumulator, AddressMode.IndexedIndirect),
            0xC2 => (Operation.Discard, AddressMode.Immediate),
            0xC3 => (Operation.DecrementCompare, AddressMode.IndexedIndirect),
            0xC4 => (Operation.CompareY, AddressMode.ZeroPage),
            0xC5 => (Operation.CompareAccumulator, AddressMode.ZeroPage),
            0xC6 => (Operation.Decrement, AddressMode.ZeroPage),
            0xC7 => (Operation.DecrementCompare, AddressMode.ZeroPage),
            0xC8 => (Operation.IncrementY, AddressMode.Implied),
            0xC9 => (Operation.CompareAccumulator, AddressMode.Immediate),
            0xCA => (Operation.DecrementX, AddressMode.Implied),
            0xCB => (Operation.SubtractFromAccumulatorAndX, AddressMode.Immediate),
            0xCC => (Operation.CompareY, AddressMode.Absolute),
            0xCD => (Operation.CompareAccumulator, AddressMode.Absolute),
            0xCE => (Operation.Decrement, AddressMode.Absolute),
            0xCF => (Operation.DecrementCompare, AddressMode.Absolute),
            0xD0 => (Operation.BranchIfNotEqual, AddressMode.Relative),
            0xD1 => (Operation.CompareAccumulator, AddressMode.IndirectIndexed),
            0xD3 => (Operation.DecrementCompare, AddressMode.IndirectIndexed),
            0xD4 => (Operation.Discard, AddressMode.ZeroPageX),
            0xD5 => (Operation.CompareAccumulator, AddressMode.ZeroPageX),
            0xD6 => (Operation.Decrement, AddressMode.ZeroPageX),
            0xD7 => (Operation.DecrementCompare, AddressMode.ZeroPageX),
            0xD8 => (Operation.ClearDecimal, AddressMode.Implied),
            0xD9 => (Operation.CompareAccumulator, AddressMode.AbsoluteY),
            0xDA => (Operation.Discard, AddressMode.Implied),
            0xDB => (Operation.DecrementCompare, AddressMode.AbsoluteY),
            0xDC => (Operation.Discard, AddressMode.AbsoluteX),
            0xDD => (Operation.CompareAccumulator, AddressMode.AbsoluteX),
            0xDE => (Operation.Decrement, AddressMode.AbsoluteX),
            0xDF => (Operation.DecrementCompare, AddressMode.AbsoluteX),
            0xE0 => (Operation.CompareX, AddressMode.Immediate),
            0xE1 => (Operation.SubtractWithCarry, AddressMode.IndexedIndirect),
            0xE2 => (Operation.Discard, AddressMode.Immediate),
            0xE3 => (Operation.IncrementSubtract, AddressMode.IndexedIndirect),
            0xE4 => (Operation.CompareX, AddressMode.ZeroPage),
            0xE5 => (Operation.SubtractWithCarry, AddressMode.ZeroPage),
            0xE6 => (Operation.Increment, AddressMode.ZeroPage),
            0xE7 => (Operation.IncrementSubtract, AddressMode.ZeroPage),
            0xE8 => (Operation.IncrementX, AddressMode.Implied),
            0xE9 => (Operation.SubtractWithCarry, AddressMode.Immediate),
            0xEA => (Operation.NoOperation, AddressMode.Implied),
            0xEB => (Operation.SubtractWithCarry, AddressMode.Immediate),
            0xEC => (Operation.CompareX, AddressMode.Absolute),
            0xED => (Operation.SubtractWithCarry, AddressMode.Absolute),
            0xEE => (Operation.Increment, AddressMode.Absolute),
            0xEF => (Operation.IncrementSubtract, AddressMode.Absolute),
            0xF0 => (Operation.BranchIfEqual, AddressMode.Relative),
            0xF1 => (Operation.SubtractWithCarry, AddressMode.IndirectIndexed),
            0xF3 => (Operation.IncrementSubtract, AddressMode.IndirectIndexed),
            0xF4 => (Operation.Discard, AddressMode.ZeroPageX),
            0xF5 => (Operation.SubtractWithCarry, AddressMode.ZeroPageX),
            0xF6 => (Operation.Increment, AddressMode.ZeroPageX),
            0xF7 => (Operation.IncrementSubtract, AddressMode.ZeroPageX),
            0xF8 => (Operation.SetDecimal, AddressMode.Implied),
            0xF9 => (Operation.SubtractWithCarry, AddressMode.AbsoluteY),
            0xFA => (Operation.Discard, AddressMode.Implied),
            0xFB => (Operation.IncrementSubtract, AddressMode.AbsoluteY),
            0xFC => (Operation.Discard, AddressMode.AbsoluteX),
            0xFD => (Operation.SubtractWithCarry, AddressMode.AbsoluteX),
            0xFE => (Operation.Increment, AddressMode.AbsoluteX),
            0xFF => (Operation.IncrementSubtract, AddressMode.AbsoluteX),
            _ => null
        };
        if (decoded is not { } instruction)
        {
            return null;
        }

        var (operation, mode) = instruction;
        int Resolve(int displacement)
        {
            if (copy.HasValue)
            {
                return offset + displacement;
            }
            if (nextBank is not int start)
            {
                return cartridge.ProgramOffset((ushort)(address + displacement));
            }
            if (address + displacement >= 8192)
            {
                return start + address + displacement - 8192;
            }
            return offset + displacement;
        }

        var location = new CodeLocation(address, offset, null, null);
        if (mode is AddressMode.Implied or AddressMode.Accumulator)
        {
            return new Instruction(location, operation, 0, opcode, mode);
        }

        var wide = mode is AddressMode.Absolute or AddressMode.AbsoluteX or AddressMode.AbsoluteY or AddressMode.Indirect;
        if (address == 0xFFFF || (wide && address == 0xFFFE) ||
            copy.HasValue && (offset + 1 >= bytes.Length || wide && offset + 2 >= bytes.Length))
        {
            return null;
        }
        var low = Resolve(1);
        ushort operand = bytes[low];
        location = location with { OperandOffset = low };
        if (wide)
        {
            var high = Resolve(2);
            operand |= (ushort)(bytes[high] << 8);
            location = location with { HighOffset = high };
        }
        return new Instruction(location, operation, operand, opcode, mode);
    }
}
