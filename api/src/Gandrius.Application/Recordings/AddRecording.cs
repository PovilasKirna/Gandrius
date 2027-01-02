using Gandrius.Application.Admin;

namespace Gandrius.Application.Recordings;

/// <summary>
/// Keeps a sound that wasn't made here, such as one joined from the good halves of two others. It waits beside the earlier
/// ones until a person chooses it.
/// </summary>
public sealed class AddRecording(IRecordingStore recordings, ISoundReader sounds, IRecordingFiles files, TimeProvider clock)
{
    /// <summary>A line of the course takes about two seconds, which is 16,000 bytes.</summary>
    public const int MaxBytes = 500_000;

    public const int MaxLetters = 200;

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    /// <returns>Null when it's there now, also when it was before.</returns>
    /// <exception cref="RecordingNotSavedException">The store refused it.</exception>
    public async Task<AddProblem?> ExecuteAsync(
        SentRecording sent, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        if (content.IsEmpty || sounds.FindLength(content) is not { } length || length > Longest)
        {
            return AddProblem.NoSound;
        }

        var file = new RecordingFile(content);
        if (file.Hash != sent.Recording.Hash)
        {
            return AddProblem.AnotherFile;
        }

        // Each time that a file is saved counts towards the store's limit.
        if (await recordings.FindAsync(file.Hash, cancellationToken) is { } known)
        {
            return (known.Text, known.Voice) == (sent.Recording.Text, sent.Recording.Voice) ? null : AddProblem.OfAnotherText;
        }

        // First the file. A row without one would be silent.
        await files.SaveAsync(file, cancellationToken);
        await recordings.AddAsync(sent, clock.GetUtcNow(), cancellationToken);
        return null;
    }
}

/// <param name="MadeFrom">In the words of whoever made it, for the person who listens to it.</param>
public sealed record SentRecording(Recording Recording, string MadeFrom, Author By);

public enum AddProblem
{
    /// <summary>It isn't an mp3 as the others are, or it's far too long.</summary>
    NoSound,

    /// <summary>It isn't the one that was announced, or not all of it arrived.</summary>
    AnotherFile,

    /// <summary>It's there, as the recording of another text or in another voice.</summary>
    OfAnotherText,
}
