namespace Gandrius.Application.Recordings;

/// <summary>What was ordered, by whom, and what it cost. It's written down before anything is paid.</summary>
public interface IRecordingOrderStore
{
    /// <returns>False when it's there already, or when a list has a line with this id.</returns>
    Task<bool> AddAsync(RecordingOrder order, Guid by, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>Adds the recording, but no text plays it yet.</summary>
    Task NoteMadeAsync(Guid id, Recording recording, int credits, DateTimeOffset at, CancellationToken cancellationToken);

    Task NoteProblemAsync(
        Guid id, RecordingProblem problem, int credits, DateTimeOffset at, CancellationToken cancellationToken);

    Task<OrderedRecording?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <returns>What each person's orders have cost since then, the most first.</returns>
    Task<IReadOnlyList<UsedCredits>> CountCreditsAsync(DateTimeOffset since, CancellationToken cancellationToken);
}

/// <summary>What became of an order. Without a recording and a problem, it's still being made.</summary>
/// <param name="At">When it was ordered.</param>
/// <param name="Credits">What it cost, or the price as long as nobody knows.</param>
public sealed record OrderedRecording(
    Guid Id, DateTimeOffset At, int Credits, Recording? Recording, RecordingProblem? Problem)
{
    /// <summary>Longer than ElevenLabs and the store together may take.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);

    /// <summary>When the server stopped in the middle, nobody could write that down. So it shows only with time.</summary>
    public OrderedRecording AsOf(DateTimeOffset now) =>
        this is { Recording: null, Problem: null } && At < LostBefore(now)
            ? this with { Problem = RecordingProblem.NoAnswer }
            : this;

    /// <summary>An order from before this time gets no answer any more.</summary>
    public static DateTimeOffset LostBefore(DateTimeOffset now) => now - Longest;
}

/// <param name="By">Whose account it was.</param>
/// <param name="Name">What the others call them. Null when their account was erased.</param>
public sealed record UsedCredits(Guid By, string? Name, int Credits);

/// <summary>Why there's no recording. The database keeps these names.</summary>
public enum RecordingProblem
{
    /// <summary>The key's own limit is reached, or the account has no credits left. Nothing was spent.</summary>
    NoCredits,

    /// <summary>ElevenLabs said no. Nothing was spent.</summary>
    Refused,

    /// <summary>ElevenLabs didn't answer, or this server stopped in the middle. It may have cost something.</summary>
    NoAnswer,

    /// <summary>It was read, but without a clear pause before the last word. The credits are gone.</summary>
    NotCut,

    /// <summary>It was read, but the store didn't take it. The credits are gone.</summary>
    NotSaved,
}
