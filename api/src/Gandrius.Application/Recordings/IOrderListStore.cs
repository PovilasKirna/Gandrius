namespace Gandrius.Application.Recordings;

/// <summary>The lists, and which run works on one. What became of a line is in <see cref="IRecordingOrderStore"/>.</summary>
public interface IOrderListStore
{
    /// <returns>
    /// The id of the list that counts: this one, also when it was there already, or the one that isn't finished yet. Null when
    /// one of the orders was there already, by itself or on another list.
    /// </returns>
    Task<Guid?> AddAsync(OrderList list, DateTimeOffset at, CancellationToken cancellationToken);

    Task<OrderListProgress?> FindAsync(Guid list, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The one that was begun last, finished or not.</summary>
    Task<OrderListProgress?> FindLatestAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// The lines after this number that had their turn. The one that's being made isn't there yet. An earlier line is there
    /// again when its answer came after it counted as lost.
    /// </summary>
    Task<IReadOnlyList<MadeLine>> ListMadeAsync(
        Guid list, int after, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Wishes that a list stops. The run that has it finishes the line in hand and ends it. Without a run, it ends now.
    /// </summary>
    Task StopAsync(Guid list, Guid by, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>Takes the list that isn't finished, so that no other run works on it.</summary>
    /// <param name="until">From then on, the run counts as dead and another one can take the list.</param>
    /// <returns>Null when there's none, or when another run has it.</returns>
    Task<OrderListTurn?> TakeAsync(Guid run, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken);

    /// <param name="last">How many of the lines that were ordered last.</param>
    Task<OrderListRest> ReadRestAsync(Guid list, int last, CancellationToken cancellationToken);

    /// <summary>Writes down the order of the next line, unless someone wished to stop, and keeps the list until then.</summary>
    Task<TurnResult> OrderAsync(
        OrderListTurn turn, RecordingOrder order, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken);

    /// <returns>
    /// Why it ended: <see cref="OrderListEnd.Stopped"/> instead of done, when someone wished that. Null when another run has
    /// the list by now.
    /// </returns>
    Task<OrderListEnd?> EndAsync(OrderListTurn turn, OrderListEnd why, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>Lets the next run take the list at once, unless someone wished to stop.</summary>
    Task<TurnResult> GiveBackAsync(OrderListTurn turn, CancellationToken cancellationToken);
}

/// <summary>One run that has a list.</summary>
/// <param name="By">Who began the list.</param>
public sealed record OrderListTurn(Guid Run, Guid List, Guid By);

/// <param name="Next">Null when each line was ordered.</param>
/// <param name="Last">What became of the lines before it, the last one first.</param>
public sealed record OrderListRest(RecordingOrder? Next, IReadOnlyList<OrderedRecording> Last);

/// <summary>What became of something that a run wanted to do with its list.</summary>
public enum TurnResult
{
    Done,

    /// <summary>Someone wished it. Nothing was done, and the run still has the list.</summary>
    HasToStop,

    /// <summary>The run was given up for dead, and another one has the list. Nothing was done.</summary>
    Lost,
}
