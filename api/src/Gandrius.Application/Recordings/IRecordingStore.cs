namespace Gandrius.Application.Recordings;

/// <summary>Knows which recordings there are, and which one each text plays. The sounds are in <see cref="IRecordingFiles"/>.</summary>
public interface IRecordingStore
{
    /// <returns>The recording that each text plays, in the order of the texts.</returns>
    Task<IReadOnlyList<Recording>> ListSpokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// A talk has two voices, and plays each text in the voice of the person who says it. These are the ones that were chosen
    /// for that, and nothing else plays them.
    /// </summary>
    /// <returns>At most one for each text and voice, in the order of the texts.</returns>
    Task<IReadOnlyList<Recording>> ListSpokenByVoiceAsync(CancellationToken cancellationToken);

    /// <summary>Lets each text play its recording, unless it has one by now. That one stays.</summary>
    /// <param name="byVoice">The same for a text in one voice.</param>
    /// <returns>How many were added.</returns>
    Task<int> AddMissingAsync(
        IReadOnlyList<Recording> recordings,
        IReadOnlyList<Recording> byVoice,
        DateTimeOffset at,
        CancellationToken cancellationToken);

    Task<Recording?> FindAsync(string hash, CancellationToken cancellationToken);

    /// <summary>Adds one and notes it in the history, but no text plays it yet. Adding it again changes nothing.</summary>
    /// <exception cref="RecordingNotSavedException">It's the recording of another text or voice.</exception>
    Task AddAsync(SentRecording sent, DateTimeOffset at, CancellationToken cancellationToken);
}
