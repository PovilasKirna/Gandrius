namespace Gandrius.Application.Recordings;

public interface ISoundReader
{
    /// <returns>Null when it isn't an mp3 with 44,100 samples a second from beginning to end.</returns>
    TimeSpan? FindLength(ReadOnlyMemory<byte> mp3);
}
