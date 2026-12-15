using System.Text.Json;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void typed_action_should_replace_only_a_known_dispatch_result_using_both_live_positions()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 01 85 10 a6 15 bd 00 04 85 30 bd 10 04 85 31
            a6 30 a4 31 20 2a 80
            0a a8 b9 26 80 48 b9 25 80 48 60 ea ea ea
            40 80 45 80 ea
            86 40 84 41 a4 41 c4 11 f0 01 ea a4 40 c4 10 90 03 a9 00 60 a9 01 60
            c6 30 4c 4b 80 e6 30 4c 4b 80
            a6 15 a5 30 9d 00 04 a5 31 9d 10 04 4c 04 80
            """);
        var files = Trace(cartridge, 1, [0x8041, 0x8046]);
        var root = Directory.CreateTempSubdirectory();
        var profile = new { target = "horizontal-action.ram-400-410/1" };
        var profiles = new Dictionary<string, object> { [cartridge.ImageSha256.ToLowerInvariant()] = profile };
        var manifest = new { contract = "retro.gameplay/1", id = "avoid", operation = "Replace", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), """
            public override HorizontalAction ChooseAction(ActionChoice choice)
            {
                if (choice.Slot == 2 && choice.Entry.Y == choice.Other.Y && choice.Entry.X < choice.Other.X &&
                    choice.Original == HorizontalAction.IncreaseX)
                {
                    return HorizontalAction.DecreaseX;
                }
                return base.ChooseAction(choice);
            }
            """);
        byte[] Run(byte slot, byte row)
        {
            var program = CompileGameSources(files);
            var console = DendyConsole.PowerOn(cartridge);
            console.FrameStarting += (frame, ram, pads) =>
            {
                ram[0x15] = slot;
                ram[0x410 + slot] = row;
            };
            new GameMods().Install(root.FullName, console, program);
            var values = new List<byte>();
            console.BeforeInstruction(4, (frame, pc, offset, ram, registers) =>
            {
                if (values.Count < 3)
                {
                    values.Add(ram[0x400 + slot]);
                }
            });
            console.RunFrame(program);
            return values.ToArray();
        }

        // Act
        var approaching = Run(2, 0);
        var otherRow = Run(2, 4);
        var otherSlot = Run(1, 0);

        // Assert
        Assert.That(approaching, Is.EqualTo(new byte[] { 0, 255, 254 }));
        Assert.That(otherRow, Is.EqualTo(new byte[] { 0, 1, 0 }));
        Assert.That(otherSlot, Is.EqualTo(new byte[] { 0, 1, 0 }));
        root.Delete(true);
    }
}
