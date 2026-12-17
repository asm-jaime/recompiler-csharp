using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ResetMapperTests : BoardFixture
{
    [Test]
    public void mapper_60_should_advance_collection_on_soft_reset()
    {
        // Arrange
        var console = Start(60, 4, 4);
        var program = new Loop(console);

        // Act
        console.ResetPressed = true;
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 2, 3, 2, 3 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(8));
    }

    [Test]
    public void mapper_230_should_advance_collection_on_soft_reset()
    {
        // Arrange
        var console = Start(230, 40, 0);
        var program = new Loop(console);

        // Act
        console.ResetPressed = true;
        console.RunFrame(program);
        console.RunFrame(program);
        var initial = Banks(console);
        console.Write(0x8000, 0x25);

        // Assert
        Assert.That(initial, Is.EqualTo(new[] { 16, 17, 18, 19 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 26, 27, 26, 27 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_233_should_advance_collection_on_soft_reset()
    {
        // Arrange
        var console = Start(233, 64, 0);
        var program = new Loop(console);

        // Act
        console.ResetPressed = true;
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 64, 65, 66, 67 }));
    }

    private sealed class Loop(DendyConsole console) : IRecompiledProgram
    {
        public void Step(RecompiledMachine machine) => console.Read(0);
    }
}
