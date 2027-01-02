namespace Gandrius.Infrastructure.Recordings;

/// <summary>
/// An mp3 is a row of frames, each about 26 milliseconds long. Leaving some out gives a shorter mp3 with the same quality, and
/// without a program that can make one.
/// </summary>
internal sealed class Mp3Frames
{
    public const int SampleRate = 44_100;
    public const int SamplesInFrame = 1152;

    private const int HeaderLength = 4;

    /// <summary>For MPEG 1, layer 3, in thousands of bits per second.</summary>
    private static readonly int[] BitRates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];

    private readonly ReadOnlyMemory<byte> _file;
    private readonly List<int> _starts = [];

    private Mp3Frames(ReadOnlyMemory<byte> file) => _file = file;

    public int Count => _starts.Count - 1;

    /// <summary>Whether nothing else comes after the last one.</summary>
    public bool IsWhole => _starts[^1] == _file.Length;

    /// <returns>Null when it isn't an mp3 with 44,100 samples a second, as the ones we order are.</returns>
    public static Mp3Frames? Read(ReadOnlyMemory<byte> file)
    {
        var frames = new Mp3Frames(file);
        var bytes = file.Span;
        var first = SkipTags(bytes);
        var at = first;
        while (LengthOfFrame(bytes[at..]) is { } length && at + length <= bytes.Length)
        {
            // The first can be a list of numbers about the whole file, which a shorter one makes wrong.
            if (at != first || !HoldsNumbers(bytes.Slice(at, length)))
            {
                frames._starts.Add(at);
            }

            at += length;
        }

        frames._starts.Add(at);
        return frames.Count > 0 ? frames : null;
    }

    public ReadOnlyMemory<byte> From(int frame) => _file[_starts[frame].._starts[^1]];

    private static int SkipTags(ReadOnlySpan<byte> file) =>
        file.Length > 10 && file.StartsWith("ID3"u8)
            ? Math.Min(file.Length, 10 + ((file[6] << 21) | (file[7] << 14) | (file[8] << 7) | file[9]))
            : 0;

    private static int? LengthOfFrame(ReadOnlySpan<byte> bytes)
    {
        // Eleven ones, then MPEG 1 and layer 3. The last bit doesn't matter.
        if (bytes.Length < HeaderLength || bytes[0] != 0xFF || (bytes[1] & 0xFE) != 0xFA)
        {
            return null;
        }

        var bitRate = bytes[2] >> 4;
        var isOtherSampleRate = (bytes[2] & 0b1100) != 0;
        if (bitRate is 0 || bitRate >= BitRates.Length || isOtherSampleRate)
        {
            return null;
        }

        var padding = (bytes[2] >> 1) & 1;
        return (SamplesInFrame / 8 * BitRates[bitRate] * 1000 / SampleRate) + padding;
    }

    private static bool HoldsNumbers(ReadOnlySpan<byte> frame) =>
        frame.IndexOf("Xing"u8) >= 0 || frame.IndexOf("Info"u8) >= 0;
}
