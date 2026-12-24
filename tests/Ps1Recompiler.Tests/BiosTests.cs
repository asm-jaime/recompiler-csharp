using FluentAssertions;
using Ps1Recompiler.Host;
using Ps1Recompiler.Runtime;

namespace Ps1Recompiler.Tests;

public sealed class BiosTests
{
    [Test]
    public void bundled_bios_should_be_used_when_no_dump_is_requested()
    {
        // Arrange
        var locator = new BiosLocator();

        // Act
        var bios = locator.Load(null, "I");

        // Assert
        bios.Name.Should().Be("OpenBIOS");
        bios.Contents.Should().HaveCount(Ps1Console.BiosSize);
    }

    [Test]
    public void requested_bios_file_should_replace_the_bundled_one()
    {
        // Arrange
        var path = Path.GetTempFileName();
        File.WriteAllBytes(path, new byte[Ps1Console.BiosSize]);

        // Act
        var bios = new BiosLocator().Load(path, "I");
        File.Delete(path);

        // Assert
        bios.Name.Should().Be(path);
        bios.Contents.Should().OnlyContain(value => value == 0);
    }

    [Test]
    public void bundled_bios_should_reach_its_disc_check_without_a_disc()
    {
        // Arrange
        var lines = new List<string>();
        var console = new Ps1Console(new BiosLocator().Load(null, "A").Contents, null, "A") { Console = lines.Add };

        // Act
        for (var frame = 0; frame < 120; frame++)
        {
            console.RunFrame();
        }

        // Assert
        lines.Should().Contain(line => line.Contains("OpenBios"));
    }
}
