using Gandrius.Infrastructure.Recordings;

namespace Gandrius.Infrastructure.Tests.Recordings;

public sealed class SoundReaderTests
{
    private static readonly byte[] Kava = File.ReadAllBytes("Recordings/kava.mp3");

    private readonly SoundReader _reader = new();

    [Fact]
    public void ARecordingHasALength() => Assert.InRange(_reader.FindLength(Kava)!.Value.TotalSeconds, 1, 3);

    /// <summary>Only the first frame can be numbers about the file instead of sound.</summary>
    [Fact]
    public void FramesThatLookLikeNumbersStillTakeTime()
    {
        const int FrameLength = 417;
        var mp3 = new byte[101 * FrameLength];
        for (var at = 0; at < mp3.Length; at += FrameLength)
        {
            ((byte[])[0xFF, 0xFB, 0x90, 0x00, .. "Xing"u8]).CopyTo(mp3, at);
        }

        Assert.Equal(100 * 1152 / 44_100.0, _reader.FindLength(mp3)!.Value.TotalSeconds, precision: 3);
    }

    [Fact]
    public void AnythingElseHasNone()
    {
        Assert.Null(_reader.FindLength(default));
        Assert.Null(_reader.FindLength("<html>"u8.ToArray()));
        Assert.Null(_reader.FindLength((byte[])[.. Kava, .. "<html>"u8]));
        Assert.Null(_reader.FindLength(Kava.AsMemory(..^1)));
    }
}
