using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class GameHostTests
{
    [Test]
    public void recording_should_snapshot_ram_before_the_next_frame_finishes_an_increment()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var image = new NromImage();
            image.Bytes[image.ProgramStart + 0x3FFD] = 0x80;
            new byte[] { 0xEA, 0xA5, 0, 0xE6, 2, 0x4C, 3, 0x80 }.CopyTo(image.Bytes, image.ProgramStart);
            var path = Path.Combine(directory.FullName, "counter.nes");
            File.WriteAllBytes(path, image.Bytes);
            var cartridge = NromCartridge.FromINes(image.Bytes);
            var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);

            // Act
            var result = new GameHost().Run([path, "--record", directory.FullName, "1"], program, cartridge.ImageSha256);

            // Assert
            Assert.That(result, Is.Zero);
            var ram = File.ReadAllBytes(Path.Combine(directory.FullName, "ram.bin"));
            Assert.That(ram[2], Is.EqualTo(3422 & 255));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
