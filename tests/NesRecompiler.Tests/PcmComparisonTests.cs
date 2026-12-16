namespace NesRecompiler.Tests;

public sealed class PcmComparisonTests
{
    [Test]
    public void pcm_should_compare_the_same_instant_at_both_rates_and_locate_a_changed_sample()
    {
        // Arrange
        var reference = Enumerable.Range(0, 147).Select(index => (short)(index * 160 - 12000)).ToArray();
        var generated = Enumerable.Range(0, 160).Select(index => (short)(index * 147 - 12000)).ToArray();

        // Act
        var original = new PcmComparison(reference, generated);
        reference[120] -= 100;
        var edited = new PcmComparison(reference, generated);

        // Assert
        Assert.That(original.FirstDifference, Is.EqualTo(-1));
        Assert.That(original.RootMeanSquareError, Is.Zero);
        Assert.That(edited.FirstDifference, Is.EqualTo(120));
        Assert.That(edited.Differences, Is.EqualTo(1));
        Assert.That(edited.RootMeanSquareError, Is.EqualTo(Math.Sqrt(10000.0 / 147)).Within(0.00001));
    }

    [Test]
    public void pcm_should_reject_missing_audio_instead_of_comparing_only_the_prefix()
    {
        // Arrange
        var reference = new short[44100];
        var truncated = new short[47990];

        // Act
        Action compare = () => _ = new PcmComparison(reference, truncated);

        // Assert
        Assert.Throws<InvalidDataException>(compare);
    }
}
