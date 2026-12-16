using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteDrawingHelpers(Dictionary<string, string> files, ActorStorage storage, string actor)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            return;
        }
        var helpers = new DrawingHelperRecovery().Find(storage).ToArray();
        if (helpers.Length == 0)
        {
            return;
        }
        var links = helpers.SelectMany(helper => new[]
        {
            (Site: helper.Load, Role: "Select"),
            (Site: helper.Return, Role: "Return"),
            (Site: helper.StoreY, Role: "StartCopy")
        }).Distinct().ToArray();
        if (links.Select(item => item.Site).Distinct().Count() != links.Length)
        {
            return;
        }
        var hooks = links.Select(item => item.Site.Code.ProgramOffset).Distinct().Order()
            .Select(offset => $"        console.BeforeInstruction(0x{offset:X5}, Observe);");
        var completed = helpers.Select(helper => helper.StoreX).Distinct()
            .Select(store => $"        console.AfterInstruction(0x{store.Code.ProgramOffset:X5}, (frame, pc, offset, ram, state) => Complete(ram, state.X));");
        var cases = new List<string>();
        foreach (var (site, role) in links)
        {
            Record(actor, "Drawing" + role, site);
            var paths = helpers.Where(helper => helper.Load == site).ToArray();
            var code = role switch
            {
                "Select" => $"Select(registers[1], ram, 0x{paths[0].Return.Pc:X4});",
                "Return" => "if (pc == returnAddress) { slot = -1; }",
                "StartCopy" => $"address = 0x{site.Code.Operand:X4} + registers[1];",
                _ => throw new InvalidOperationException()
            };
            cases.Add($"            case 0x{site.Pc:X4}: {code} break;");
        }
        foreach (var helper in helpers.DistinctBy(item => item.Call))
        {
            Record(actor, "DrawingCall", helper.Call);
            Record(actor, "DrawingStoreX", helper.StoreX);
        }
        files[$"Recompiled/{actor}/DrawingCopies.cs"] = $$"""
            using System;
            using NesRecompiler.Runtime;

            namespace Recovered.{{actor}};

            public readonly record struct SpriteCopy(int Slot, byte X, byte Y, int Sprite, byte ScreenX, byte ScreenY);

            public sealed class DrawingCopies
            {
                public event Action<SpriteCopy>? Drawn;
                private int slot = -1;
                private byte x;
                private byte y;
                private int address = -1;
                private int returnAddress;

                public DrawingCopies(DendyConsole console)
                {
            {{string.Join("\n", hooks.Concat(completed))}}
                }

                private void Select(int index, ReadOnlySpan<byte> ram, int continuation)
                {
                    slot = index;
                    x = {{ReadIndexed(storage.X.Load)}};
                    y = {{ReadIndexed(storage.Y.Load)}};
                    address = -1;
                    returnAddress = continuation;
                }

                private void Complete(ReadOnlySpan<byte> ram, int index)
                {
                    if (slot >= 0 && address >= 0 && index % 4 == 0 && (address & 255) == index)
                    {
                        Drawn?.Invoke(new SpriteCopy(slot, x, y, index / 4, ram[address + 3], ram[address]));
                    }
                    address = -1;
                }

                private void Observe(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    switch (pc)
                    {
            {{string.Join("\n", cases)}}
                    }
                }
            }
            """;
        summary.Add($"Recompiled/{actor}/DrawingCopies.cs reports sprite buffer writes inside observed drawing helpers.");
        summary.Add("Subscribe to Drawn to compare each live slot position with its copies. DMA and visibility are separate.");
    }
}
