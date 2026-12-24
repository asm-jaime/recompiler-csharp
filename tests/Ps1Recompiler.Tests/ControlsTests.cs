using FluentAssertions;
using Retro.Controls;

namespace Ps1Recompiler.Tests;

public sealed class ControlsTests
{
    private readonly ControlDefaults defaults = new(
        new Dictionary<string, string> { ["Cross"] = "X", ["Circle"] = "Z", ["Up"] = "Up" },
        new Dictionary<string, string> { ["Cross"] = "A", ["Circle"] = "B", ["Up"] = "DpadUp, LeftStickUp" });

    private string NewPath()
    {
        return Path.Combine(Directory.CreateTempSubdirectory().FullName, ControlsFile.DefaultName);
    }

    [Test]
    public void missing_controls_file_should_be_written_with_the_defaults()
    {
        // Arrange
        var path = NewPath();

        // Act
        var first = new ControlsFile(path, TextWriter.Null).Load(defaults);
        var second = new ControlsFile(path, TextWriter.Null).Load(defaults);
        first.SetKey('z', true);
        second.SetKey('z', true);

        // Assert
        File.ReadAllText(path).Should().Contain("\"Circle\": \"Z\"").And.Contain("\"Up\": \"DpadUp, LeftStickUp\"");
        first.Held.Should().Equal("Circle");
        second.Held.Should().Equal("Circle");
    }

    [Test]
    public void edited_controls_should_replace_only_the_named_buttons()
    {
        // Arrange
        var path = NewPath();
        File.WriteAllText(path, """
            {
              // swap the confirm buttons
              "keyboard": { "Circle": "Space, KeypadEnter" },
              "gamepad": { "Cross": "b", "Circle": "RightTrigger", },
            }
            """);

        // Act
        var controls = new ControlsFile(path, TextWriter.Null).Load(defaults);
        controls.SetKey('z', true);
        controls.SetKey('x', true);
        var keyboard = controls.Held.ToArray();
        controls.Clear();
        controls.SetButton(0, 1, true);
        controls.SetAxis(0, 5, 32000);
        var gamepad = controls.Held.ToArray();
        controls.SetAxis(0, 5, 0);
        var released = controls.Held.ToArray();

        // Assert
        keyboard.Should().Equal("Cross");
        gamepad.Should().BeEquivalentTo("Cross", "Circle");
        released.Should().Equal("Cross");
    }

    [Test]
    public void wrong_names_should_be_reported_and_the_rest_should_work()
    {
        // Arrange
        var path = NewPath();
        var report = new StringWriter();
        File.WriteAllText(path, """{ "keyboard": { "Cros": "Q", "Up": "W, Banana" }, "pad": {} }""");

        // Act
        var controls = new ControlsFile(path, report).Load(defaults);
        controls.SetKey('w', true);

        // Assert
        controls.Held.Should().Equal("Up");
        report.ToString().Should().Contain("\"Cros\"").And.Contain("\"Banana\"").And.Contain("\"pad\"");
    }

    [Test]
    public void broken_controls_file_should_keep_its_text_and_use_the_defaults()
    {
        // Arrange
        var path = NewPath();
        var report = new StringWriter();
        File.WriteAllText(path, "{ \"keyboard\": ");

        // Act
        var controls = new ControlsFile(path, report).Load(defaults);
        controls.SetKey('x', true);

        // Assert
        controls.Held.Should().Equal("Cross");
        File.ReadAllText(path).Should().Be("{ \"keyboard\": ");
        report.ToString().Should().Contain("default controls");
    }

    [Test]
    public void unplugged_gamepad_should_release_its_buttons()
    {
        // Arrange
        var controls = new ControlsFile(NewPath(), TextWriter.Null).Load(defaults);
        controls.SetButton(1, 0, true);
        controls.SetAxis(2, 1, -32000);

        // Act
        controls.RemoveDevice(1);

        // Assert
        controls.Held.Should().Equal("Up");
    }
}
