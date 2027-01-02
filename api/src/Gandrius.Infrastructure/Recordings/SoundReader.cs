using Gandrius.Application.Recordings;

namespace Gandrius.Infrastructure.Recordings;

internal sealed class SoundReader : ISoundReader
{
    public TimeSpan? FindLength(ReadOnlyMemory<byte> mp3) =>
        Mp3Frames.Read(mp3) is { IsWhole: true } frames
            ? TimeSpan.FromSeconds((double)frames.Count * Mp3Frames.SamplesInFrame / Mp3Frames.SampleRate)
            : null;
}
