using System;
using System.IO;

public sealed class PcmComparison
{
    private const int ReferenceRate = 44100;
    private const int GeneratedRate = 48000;
    public int FirstDifference { get; private set; } = -1;
    public int Differences { get; private set; }
    public double RootMeanSquareError { get; private set; }

    public PcmComparison(short[] reference, short[] generated)
    {
        var durationDifference = (long)reference.Length * GeneratedRate - (long)generated.Length * ReferenceRate;
        if (reference.Length == 0 || generated.Length == 0 || Math.Abs(durationDifference) >= GeneratedRate)
        {
            throw new InvalidDataException($"Unexpected PCM duration. Reference {reference.Length}, generated {generated.Length} samples.");
        }
        double squaredError = 0;
        for (var index = 0; index < reference.Length; index++)
        {
            var position = (long)index * GeneratedRate;
            var left = (int)(position / ReferenceRate);
            var fraction = position % ReferenceRate;
            var right = Math.Min(left + 1, generated.Length - 1);
            var interpolated = (generated[left] * (ReferenceRate - fraction) + generated[right] * fraction) / (double)ReferenceRate;
            var error = Math.Round(interpolated) - reference[index];
            if (error != 0)
            {
                if (Differences == 0)
                {
                    FirstDifference = index;
                }
                Differences++;
                squaredError += error * error;
            }
        }
        RootMeanSquareError = Math.Sqrt(squaredError / reference.Length);
    }
}
