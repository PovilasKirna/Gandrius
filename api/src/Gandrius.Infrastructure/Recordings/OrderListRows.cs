using Gandrius.Application.Recordings;

namespace Gandrius.Infrastructure.Recordings;

/// <summary>Many orders that the server makes one after the other, and how far that is.</summary>
internal sealed class StoredOrderList
{
    public required Guid Id { get; init; }

    public required Guid By { get; init; }

    public required DateTimeOffset At { get; init; }

    /// <summary>The price of all lines together.</summary>
    public required int Credits { get; init; }

    /// <summary>The run that works on it. Null between two runs.</summary>
    public Guid? Run { get; set; }

    /// <summary>From then on, the run counts as dead.</summary>
    public DateTimeOffset? RunUntil { get; set; }

    /// <summary>Who wished that it stops.</summary>
    public Guid? StopBy { get; set; }

    public DateTimeOffset? StopAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public OrderListEnd? EndedBecause { get; set; }

    public static StoredOrderList From(OrderList list, DateTimeOffset at) => new()
    {
        Id = list.Id,
        By = list.By,
        At = at.ToUniversalTime(),
        Credits = list.Credits,
    };

    public bool IsFree(DateTimeOffset now) => Run is null || RunUntil <= now;

    public void Finish(OrderListEnd why, DateTimeOffset at) =>
        (Run, RunUntil, EndedAt, EndedBecause) = (null, null, at.ToUniversalTime(), why);
}

/// <summary>One line of a list. Once it's its turn, there's an order with the same id.</summary>
internal sealed class StoredOrderListLine
{
    public required Guid ListId { get; init; }

    /// <summary>From 1, in the order in which they're made.</summary>
    public required int Number { get; init; }

    public required Guid OrderId { get; init; }

    public required string Text { get; init; }

    public required Voice Voice { get; init; }

    public required RecordingWay Way { get; init; }

    public required string Reads { get; init; }

    public string? Meaning { get; init; }

    public static StoredOrderListLine From(Guid listId, int number, RecordingOrder order) => new()
    {
        ListId = listId,
        Number = number,
        OrderId = order.Id,
        Text = order.Text,
        Voice = order.Voice,
        Way = order.Way,
        Reads = order.Reads,
        Meaning = order.Meaning,
    };

    public RecordingOrder ToOrder() =>
        RecordingOrder.Read(OrderId, Text, Voice, Way, Reads, Meaning)
            ?? throw new InvalidOperationException($"Line {Number} of the list {ListId} can't be ordered any more");
}
