using System;
using System.IO;
using System.Linq;

public sealed class PcmReport
{
    public static int Main(string[] args)
    {
        return new PcmReport().Compare(args[0], args[1], int.Parse(args[2]));
    }

    private int Compare(string referenceDirectory, string generatedDirectory, int frames)
    {
        var counts = File.ReadLines(Path.Combine(referenceDirectory, "samples.txt")).Select(int.Parse).ToArray();
        if (counts.Length != frames || counts.Any(count => count <= 0))
        {
            throw new InvalidDataException("Missing reference audio frames.");
        }
        var reference = Read(Path.Combine(referenceDirectory, "stereo.pcm"), 2);
        var generated = Read(Path.Combine(generatedDirectory, "audio.pcm"), 1);
        if (counts.Sum() != reference.Length)
        {
            throw new InvalidDataException("Reference sample count differs from the frame log.");
        }
        var comparison = new PcmComparison(reference, generated);
        Console.WriteLine($"PCM reference {reference.Length} at 44100 Hz, generated {generated.Length} at 48000 Hz");
        Console.WriteLine($"First nonzero sample at native rates, reference {Array.FindIndex(reference, sample => sample != 0)}, generated {Array.FindIndex(generated, sample => sample != 0)}");
        Console.WriteLine($"44100 Hz linear interpolation, differences {comparison.Differences}, RMS error {comparison.RootMeanSquareError:F3}");
        if (comparison.Differences == 0)
        {
            return 0;
        }
        var frame = 0;
        var offset = comparison.FirstDifference;
        while (offset >= counts[frame])
        {
            offset -= counts[frame];
            frame++;
        }
        Console.WriteLine($"First difference at sample {comparison.FirstDifference}, frame {frame + 1} offset {offset}");
        return 1;
    }

    private short[] Read(string path, int channels)
    {
        using (var reader = new BinaryReader(File.OpenRead(path)))
        {
            var stride = channels * sizeof(short);
            if (reader.BaseStream.Length % stride != 0)
            {
                throw new InvalidDataException($"Incomplete PCM sample in {path}.");
            }
            var samples = new short[reader.BaseStream.Length / stride];
            for (var index = 0; index < samples.Length; index++)
            {
                samples[index] = reader.ReadInt16();
                if (channels == 2 && samples[index] != reader.ReadInt16())
                {
                    throw new InvalidDataException($"Reference channels differ at sample {index}.");
                }
            }
            return samples;
        }
    }
}
