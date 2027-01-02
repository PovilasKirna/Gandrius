using Gandrius.Application.Recordings;

namespace Gandrius.Infrastructure.Recordings;

/// <summary>One file in the store. It's never changed or removed, so an earlier one can always be chosen again.</summary>
internal sealed class StoredRecording
{
    public required string Hash { get; init; }

    public required string Text { get; init; }

    public required Voice Voice { get; init; }

    public required RecordingWay Way { get; init; }

    public int? Number { get; init; }

    public string? Says { get; init; }

    public string? Meaning { get; init; }

    /// <summary>For one that came as a file, what Claude made it from.</summary>
    public string? MadeFrom { get; init; }

    public required DateTimeOffset AddedAt { get; init; }

    public static StoredRecording From(Recording recording, DateTimeOffset addedAt, string? madeFrom = null) => new()
    {
        Hash = recording.Hash,
        Text = recording.Text,
        Voice = recording.Voice,
        Way = recording.Way,
        Number = recording.Number,
        Says = recording.Says,
        Meaning = recording.Meaning,
        MadeFrom = madeFrom,
        AddedAt = addedAt,
    };

    public Recording ToRecording() => new(Text, Hash, Voice, Way, Number, Says, Meaning);
}

/// <summary>One press of "Make a new one", and what became of it.</summary>
internal sealed class StoredOrder
{
    public required Guid Id { get; init; }

    public required string Text { get; init; }

    public required Voice Voice { get; init; }

    public required RecordingWay Way { get; init; }

    public required string Reads { get; init; }

    public required Guid By { get; init; }

    public required DateTimeOffset At { get; init; }

    /// <summary>The price, and once it's finished what it cost.</summary>
    public required int Credits { get; set; }

    /// <summary>Null while it's being made, or when the server stopped in the middle.</summary>
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>The recording that came out of it.</summary>
    public string? Hash { get; set; }

    public RecordingProblem? Problem { get; set; }

    public static StoredOrder From(RecordingOrder order, Guid by, DateTimeOffset at) => new()
    {
        Id = order.Id,
        Text = order.Text,
        Voice = order.Voice,
        Way = order.Way,
        Reads = order.Reads,
        By = by,
        At = at.ToUniversalTime(),
        Credits = order.Credits,
    };

    /// <param name="recording">The one with its hash.</param>
    public OrderedRecording ToOrdered(StoredRecording? recording) =>
        new(Id, At, Credits, recording?.ToRecording(), Problem);
}

/// <summary>Which recording a text plays now.</summary>
internal sealed class SpokenRow
{
    public required string Text { get; init; }

    public required string Hash { get; set; }
}

/// <summary>The recording that a text plays in a talk, for the person with this voice.</summary>
internal sealed class SpokenByVoiceRow
{
    public required string Text { get; init; }

    public required Voice Voice { get; init; }

    public required string Hash { get; set; }
}
