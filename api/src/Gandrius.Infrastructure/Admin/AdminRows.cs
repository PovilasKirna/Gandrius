using System.Text.Json;
using Gandrius.Application.Admin;
using Gandrius.Application.Course;
using Gandrius.Application.Recordings;
using Gandrius.Domain.Course;
using Gandrius.Infrastructure.Course;

namespace Gandrius.Infrastructure.Admin;

/// <summary>Someone who has or had a role.</summary>
internal sealed class StoredMember
{
    public required Guid LearnerId { get; init; }

    public required string Name { get; set; }

    /// <summary>Null once it was taken away. The history still needs the name then.</summary>
    public required Role? Role { get; set; }

    /// <summary>When they got this role, or lost it.</summary>
    public required DateTimeOffset Since { get; set; }

    /// <summary>Who gave or took it. Null for a command.</summary>
    public required Guid? GivenBy { get; set; }

    public DateTimeOffset? LastHereAt { get; init; }
}

/// <summary>A key with which Claude works in someone's name.</summary>
internal sealed class StoredKey
{
    public required Guid Id { get; init; }

    public required Guid LearnerId { get; init; }

    public required string Name { get; init; }

    public required byte[] Hash { get; init; }

    /// <summary>What its owner had when they made it. They get a new one when they're signed out everywhere.</summary>
    public required Guid Stamp { get; init; }

    /// <summary>Since when its owner had their role when they made it.</summary>
    public required DateTimeOffset RoleSince { get; init; }

    public required DateTimeOffset MadeAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }

    public required DateTimeOffset EndsAt { get; init; }

    /// <summary>When someone ended it before its time.</summary>
    public DateTimeOffset? EndedAt { get; init; }
}

/// <summary>One row of the history. It never has a name or an address in it, so that erasing someone still erases them.</summary>
/// <param name="By">Whose account it was, or null for a command.</param>
/// <param name="Subject">What was changed: an account, a line, or a text.</param>
/// <param name="Before">As JSON. Null when there was nothing.</param>
/// <param name="After">As JSON. Null when nothing is left.</param>
internal sealed record StoredChange(
    long Id, DateTimeOffset At, Guid? By, ChangeKind Kind, string Subject, string? Before, string? After)
{
    /// <summary>The key with which Claude did it in their name. Null when a person did.</summary>
    public Guid? KeyId { get; init; }

    public static StoredChange OfRole(DateTimeOffset at, Guid? by, Guid learnerId, Role? before, Role? after) => new(
        Id: 0,
        at.ToUniversalTime(),
        by,
        after is null ? ChangeKind.RoleTaken : ChangeKind.RoleGiven,
        learnerId.ToString(),
        JsonOf(before),
        JsonOf(after));

    public static StoredChange OfSignOut(DateTimeOffset at, Guid by, Guid learnerId) => new(
        Id: 0, at.ToUniversalTime(), by, ChangeKind.SignedOut, learnerId.ToString(), Before: null, After: null);

    /// <param name="before">The hash of the one that was played there. Null when it was silent.</param>
    public static StoredChange OfRecording(DateTimeOffset at, Guid by, SoundPlace place, string? before, string after) => new(
        Id: 0,
        at.ToUniversalTime(),
        by,
        ChangeKind.RecordingChosen,
        place.Text,
        before is null ? null : JsonSerializer.Serialize(new { hash = before }),
        place.InTalksBy is { } voice
            ? JsonSerializer.Serialize(new { hash = after, inTalksBy = $"{voice}" })
            : JsonSerializer.Serialize(new { hash = after }));

    public static StoredChange OfAddedRecording(DateTimeOffset at, Author by, Recording recording) => new(
        Id: 0,
        at.ToUniversalTime(),
        by.Learner,
        ChangeKind.RecordingAdded,
        recording.Text,
        Before: null,
        JsonSerializer.Serialize(new { hash = recording.Hash }))
    {
        KeyId = by.Key,
    };

    /// <returns>For a recording that was chosen for talks, the voice that plays it there.</returns>
    public Voice? ReadVoiceInTalks() => Enum.TryParse<Voice>(ValueOf(After, "inTalksBy"), out var voice) ? voice : null;

    /// <returns>One of the texts in <see cref="Before"/> or <see cref="After"/>, if it's there.</returns>
    public static string? ValueOf(string? json, string name) =>
        json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json)?.GetValueOrDefault(name);

    public static ChangeKind[] LineKinds { get; } =
        [ChangeKind.LineAdded, ChangeKind.LineChanged, ChangeKind.LineTakenOut, ChangeKind.LineBroughtBack];

    public static StoredChange OfLine(
        DateTimeOffset at, Author by, ChangeKind kind, string lineId, LineState? before, LineState after) =>
        new(Id: 0, at.ToUniversalTime(), by.Learner, kind, lineId, before?.ToJson(), after.ToJson()) { KeyId = by.Key };

    public static StoredChange OfTopic(DateTimeOffset at, Author by, string topicId, TopicPlan? before, TopicPlan after) => new(
        Id: 0,
        at.ToUniversalTime(),
        by.Learner,
        before is null ? ChangeKind.TopicAdded : ChangeKind.TopicChanged,
        topicId,
        before is null ? null : CourseJson.Write(before),
        CourseJson.Write(after))
    {
        KeyId = by.Key,
    };

    public static StoredChange OfWord(DateTimeOffset at, Author by, string word) =>
        new(Id: 0, at.ToUniversalTime(), by.Learner, ChangeKind.WordAllowed, word, Before: null, After: null) { KeyId = by.Key };

    /// <summary>What a change of a line did to its texts, and to whether it's ready.</summary>
    public IReadOnlyList<FieldChange> ReadFieldChanges()
    {
        if (Kind != ChangeKind.LineChanged || LineState.Read(Before) is not { } before || LineState.Read(After) is not { } after)
        {
            return [];
        }

        var texts = LineDifference.Between(before.Line, after.Line);
        return before.IsHeld == after.IsHeld ? texts : [.. texts, new(LineField.Ready, IsReady(before), IsReady(after))];

        static string IsReady(LineState state) => state.IsHeld ? "Not yet" : "Yes";
    }

    /// <summary>What a change of a topic did. Nothing when it was new.</summary>
    /// <param name="nameOf">The name of a topic.</param>
    public IReadOnlyList<FieldChange> ReadTopicChanges(Func<string, string> nameOf) => Before is null || After is null
        ? []
        : TopicDifference.Between(CourseJson.Read<TopicPlan>(Before), CourseJson.Read<TopicPlan>(After), nameOf);

    /// <summary>What a line said after a change of it.</summary>
    public string? ReadLineText() => LineState.Read(After)?.Line.ToWrittenText();

    private static string? JsonOf(Role? role) =>
        role is null ? null : JsonSerializer.Serialize(new { role = role.ToString() });
}

/// <summary>The database keeps these names.</summary>
internal enum ChangeKind
{
    RoleGiven,
    RoleTaken,
    RecordingChosen,

    /// <summary>By an admin, on every device.</summary>
    SignedOut,
    LineAdded,

    /// <summary>Its text, or whether it's ready.</summary>
    LineChanged,
    LineTakenOut,
    LineBroughtBack,

    /// <summary>A word is right, although the dictionary doesn't have it.</summary>
    WordAllowed,
    TopicAdded,

    /// <summary>Its texts, its place, or how many lessons it has.</summary>
    TopicChanged,

    /// <summary>It came as a file. Nothing plays it yet.</summary>
    RecordingAdded,
}
