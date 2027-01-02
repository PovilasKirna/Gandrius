namespace Gandrius.Application.Recordings;

/// <summary>All recordings of a text, and choosing the one that learners hear.</summary>
public interface IRecordingChoices
{
    /// <returns>Every recording that it can play, the newest first.</returns>
    Task<IReadOnlyList<KeptRecording>> ListAsync(SoundPlace place, CancellationToken cancellationToken);

    /// <returns>For each text, every recording there is of it, the newest first. The ones that are played are those of ordinary lines.</returns>
    Task<ILookup<string, KeptRecording>> ListAllAsync(CancellationToken cancellationToken);

    /// <returns>
    /// For each of these texts and each voice, every recording that it can play in a talk, the newest first. One that says
    /// more than the text isn't among them, because that could give away another line.
    /// </returns>
    Task<ILookup<SoundPlace, KeptRecording>> ListInTalksAsync(IReadOnlyCollection<string> texts, CancellationToken cancellationToken);

    /// <returns>For each text, the recordings that are newer than the one it plays. Only texts that have some.</returns>
    Task<IReadOnlyDictionary<string, NewRecordings>> FindNewAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Plays this recording there from now on, and notes it in the history. Whoever chooses one has heard it, so it counts
    /// as right unless someone has said something about it already.
    /// </summary>
    /// <param name="lineId">The line on the screen, for the check.</param>
    /// <returns>False when it can't play such a recording.</returns>
    Task<bool> ChooseAsync(
        SoundPlace place, string hash, string lineId, Guid by, DateTimeOffset at, CancellationToken cancellationToken);
}

/// <summary>Those that nobody has chosen, since the one that the text plays.</summary>
public sealed record NewRecordings(int Count, Recording Newest);

/// <param name="AddedAt">When it was made, or for the first ones, when they came into the database.</param>
/// <param name="IsSpoken">Whether it's played there now.</param>
/// <param name="Reads">What was typed for the voice to read. Null when it wasn't made in the panel.</param>
/// <param name="MadeFrom">For one that came as a file, what Claude made it from.</param>
public sealed record KeptRecording(
    Recording Recording, DateTimeOffset AddedAt, bool IsSpoken, string? Reads, string? MadeFrom = null);
