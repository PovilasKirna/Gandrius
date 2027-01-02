namespace Gandrius.Application.Recordings;

/// <summary>Many orders that the server makes one after the other, while nobody waits. See docs/design/making-many-recordings.md.</summary>
/// <param name="Id">From the browser, so that sending it twice saves it once.</param>
/// <param name="By">Whose account it is.</param>
public sealed record OrderList(Guid Id, Guid By, IReadOnlyList<RecordingOrder> Orders)
{
    /// <summary>Nobody may be watching, so one mistake can't cost more than this.</summary>
    public const int MaxCredits = 10_000;

    public int Credits => Orders.Sum(order => order.Credits);
}

/// <summary>Why nothing more is made. The database keeps these names.</summary>
public enum OrderListEnd
{
    /// <summary>Each line had its turn. Some can still have a problem.</summary>
    Done,

    /// <summary>Someone wished it, even if that was during the last line.</summary>
    Stopped,

    NoCredits,

    /// <summary>Several one after the other, so the next ones would probably fail too.</summary>
    TooManyProblems,

    /// <summary>The key for ElevenLabs or the store is gone.</summary>
    NoKey,

    /// <summary>The person who began it may no longer make recordings.</summary>
    NotAllowed,
}

/// <summary>How far a list is.</summary>
/// <param name="Name">What the others call the person who began it. Null when their account was erased.</param>
/// <param name="Failed">Those that had their turn, but have no recording.</param>
/// <param name="IsStopping">Someone wished it, but a line is still being made.</param>
/// <param name="End">Null while it isn't finished.</param>
public sealed record OrderListProgress(
    Guid Id,
    Guid By,
    string? Name,
    DateTimeOffset At,
    int Lines,
    int Made,
    int Failed,
    bool IsStopping,
    OrderListEnd? End);

/// <summary>What became of one line.</summary>
/// <param name="Number">From 1, in the order in which they're made.</param>
/// <param name="Text">As <see cref="SpokenText.KeyOf"/> writes it.</param>
public sealed record MadeLine(int Number, string Text, Voice Voice, Recording? Recording, RecordingProblem? Problem);
