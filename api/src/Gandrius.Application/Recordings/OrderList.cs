namespace Gandrius.Application.Recordings;

/// <summary>Many orders that the server makes one after the other, while nobody waits. See docs/design/making-many-recordings.md.</summary>
/// <param name="Id">From the browser, so that sending it twice saves it once.</param>
/// <param name="By">Whose account it is.</param>
public sealed record OrderList(Guid Id, Guid By, IReadOnlyList<RecordingOrder> Orders)
{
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
