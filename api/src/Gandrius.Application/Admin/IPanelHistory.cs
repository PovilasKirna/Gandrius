using System.ComponentModel;
using Gandrius.Application.Course;
using Gandrius.Application.Recordings;

namespace Gandrius.Application.Admin;

public interface IPanelHistory
{
    /// <param name="words">Each has to be in a line, a topic or a name. Without any, everything counts.</param>
    /// <param name="before">Only what happened before this time.</param>
    /// <param name="zone">Where a day begins for whoever looks.</param>
    Task<HistoryPage> ReadAsync(
        HistoryPart? part, string? words, DateTimeOffset? before, TimeZoneInfo zone, CancellationToken cancellationToken);
}

public enum HistoryPart
{
    Course,
    Releases,
    People,
}

/// <param name="Entries">The newest first. There can be more than fit on a screen, because a day is never cut in two.</param>
/// <param name="Before">Where the next page begins. Null when this was the last one.</param>
public sealed record HistoryPage(IReadOnlyList<HistoryEntry> Entries, DateTimeOffset? Before);

/// <summary>Something that somebody did. Which of the values it has depends on what it was.</summary>
public sealed record HistoryEntry(
    HistoryKind Kind,
    DateTimeOffset At,
    [property: Description("Their name in the panel. Null when their account was erased, or when it wasn't a person.")]
    string? By,
    [property: Description("A command or a deployment did it.")] bool IsByServer)
{
    /// <summary>Claude did it in their name.</summary>
    public bool IsWithClaude { get; init; }

    /// <summary>The line, the topic or the person. Null when it's gone.</summary>
    public string? About { get; init; }

    public Role? RoleBefore { get; init; }

    public Role? RoleAfter { get; init; }

    public Recording? RecordingBefore { get; init; }

    public Recording? RecordingAfter { get; init; }

    /// <summary>The recording was chosen for talks, and the text plays another one everywhere else.</summary>
    public bool IsInTalks { get; init; }

    /// <summary>When it was about one line.</summary>
    public string? LineId { get; init; }

    /// <summary>When it was about one topic.</summary>
    public string? TopicId { get; init; }

    /// <summary>What was changed in a line or a topic.</summary>
    public IReadOnlyList<FieldChange>? Changes { get; init; }

    /// <summary>How many lines were checked.</summary>
    public int? Lines { get; init; }

    public int? Release { get; init; }

    /// <summary>What someone said about a release.</summary>
    public string? Note { get; init; }
}

public enum HistoryKind
{
    RoleGiven,
    RoleTaken,
    SignedOut,
    RecordingChosen,

    /// <summary>It came as a file. Learners don't hear it yet.</summary>
    RecordingAdded,
    LineAdded,
    LineChanged,
    LineTakenOut,
    LineBroughtBack,

    /// <summary>A word is right, although the dictionary doesn't have it.</summary>
    WordAllowed,
    TopicAdded,

    /// <summary>Its texts, its place, or how many lessons it has.</summary>
    TopicChanged,

    /// <summary>All that someone checked in one topic on one day.</summary>
    LinesChecked,
    ReleaseMadeLive,

    /// <summary>A version that had been live before.</summary>
    WentBackToRelease,
}
