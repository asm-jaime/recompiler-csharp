using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteActionDrawing(Dictionary<string, string> files, string name, EntryStorage storage, ReturnedDecision decision)
    {
        if (new ActionDrawingRecovery(map).Find(storage, decision) is not { } drawing)
        {
            return;
        }
        var cases = new Dictionary<TraceSite, string>();
        foreach (var call in drawing.Calls)
        {
            var end = call.Continuations.Single();
            cases[call] = $"Select(ram, 0x{end.Pc:X4});";
            cases[end] = "if (pc == returnAddress) { entry = null; }";
        }
        foreach (var copy in drawing.Copies)
        {
            if (!cases.TryAdd(copy.Y, $"address = 0x{copy.Y.Code.Operand:X4} + registers[2];"))
            {
                return;
            }
        }
        foreach (var call in drawing.Calls)
        {
            Record(name, "DrawingCall", call);
            Record(name, "DrawingReturn", call.Continuations.Single());
        }
        foreach (var copy in drawing.Copies)
        {
            Record(name, "DrawingStoreY", copy.Y);
            Record(name, "DrawingStoreX", copy.X);
        }
        var hooks = cases.Keys.Select(site => site.Code.ProgramOffset).Distinct()
            .Select(offset => $"        console.BeforeInstruction(0x{offset:X5}, Observe);");
        var stores = drawing.Copies.Select(copy =>
            $"        console.AfterInstruction(0x{copy.X.Code.ProgramOffset:X5}, (frame, pc, offset, ram, state) => Copy(ram, 0x{copy.Y.Code.Operand:X4} + state.Y));");
        var branches = cases.Select(pair => $"            case 0x{pair.Key.Pc:X4}: {pair.Value} break;");
        files[$"Recompiled/{name}/DrawingCopies.cs"] = $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{name}};

            public readonly record struct SpriteCopy(Entry Entry, int Sprite, byte ScreenX, byte ScreenY);

            public sealed class DrawingCopies
            {
                public event Action<SpriteCopy>? Drawn;
                private Entry? entry;
                private int returnAddress;
                private int address = -1;

                public DrawingCopies(DendyConsole console)
                {
            {{string.Join("\n", hooks.Concat(stores))}}
                }

                private void Observe(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    switch (pc)
                    {
            {{string.Join("\n", branches)}}
                    }
                }

                private void Select(ReadOnlySpan<byte> ram, int end)
                {
                    var slot = ram[0x{{storage.Index.Code.Operand:X2}}];
                    var position = new Position(ram[0x{{decision.X.Argument.Code.Operand:X2}}], ram[0x{{decision.Y.Argument.Code.Operand:X2}}]);
                    entry = new Entry(slot, position);
                    returnAddress = end;
                    address = -1;
                }

                private void Copy(ReadOnlySpan<byte> ram, int destination)
                {
                    if (entry is { } actor && destination == address && address % 4 == 0 && address + 3 < ram.Length)
                    {
                        Drawn?.Invoke(new SpriteCopy(actor, address % 256 / 4, ram[address + 3], ram[address]));
                    }
                    address = -1;
                }
            }
            """;
    }
}
