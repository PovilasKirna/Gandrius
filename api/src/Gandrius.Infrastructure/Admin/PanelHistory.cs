using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Gandrius.Application.Admin;
using Gandrius.Application.Course;
using Gandrius.Application.Recordings;
using Gandrius.Domain.Course;
using Gandrius.Infrastructure.Checks;
using Gandrius.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Gandrius.Infrastructure.Admin;

/// <summary>Puts the changes, the checks and the releases into one list. Each keeps its own rows.</summary>
internal sealed class PanelHistory(GandriusDbContext database, IReleaseStore releases) : IPanelHistory
{
    private const int EntriesPerPage = 50;
    private const int DaysAtOnce = 14;
    private const string Nothing = "";

    public async Task<HistoryPage> ReadAsync(
        HistoryPart? part, string? words, DateTimeOffset? before, TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        var search = (words ?? Nothing).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var course = await ReadCourseAsync(cancellationToken);
        var names = await database.Members.AsNoTracking()
            .ToDictionaryAsync(member => member.LearnerId, member => member.Name, cancellationToken);
        var topics = await database.Topics.AsNoTracking()
            .ToDictionaryAsync(topic => topic.Id, topic => topic.Description.Name, cancellationToken);
        var limit = (before ?? DateTimeOffset.MaxValue).ToUniversalTime();
        List<HistoryEntry> found = [];
        while (await FindLastAsync(part, limit, cancellationToken) is { } last)
        {
            if (found.Count >= EntriesPerPage)
            {
                return new HistoryPage(found, limit);
            }

            var from = StartOf(DayOf(last, zone).AddDays(1 - DaysAtOnce), zone);
            var entries = new List<HistoryEntry>();
            if (part is null or HistoryPart.Course or HistoryPart.People)
            {
                entries.AddRange(await ReadChangesAsync(part, from, limit, names, topics, course, search, cancellationToken));
            }

            if (part is null or HistoryPart.Course)
            {
                entries.AddRange(await ReadChecksAsync(from, limit, zone, names, course, search, cancellationToken));
            }

            if (part is null or HistoryPart.Releases)
            {
                entries.AddRange(await ReadReleasesAsync(from, limit, names, search, cancellationToken));
            }

            limit = from;
            foreach (var day in entries.OrderByDescending(entry => entry.At).GroupBy(entry => DayOf(entry.At, zone)))
            {
                if (found.Count >= EntriesPerPage)
                {
                    break;
                }

                found.AddRange(day);
                limit = StartOf(day.Key, zone);
            }
        }

        return new HistoryPage(found, Before: null);
    }

    private static DateTime DayOf(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).Date;

    private static DateTimeOffset StartOf(DateTime day, TimeZoneInfo zone) =>
        new DateTimeOffset(day, zone.GetUtcOffset(day)).ToUniversalTime();

    private static ChangeKind[] KindsOf(HistoryPart? part) => part switch
    {
        HistoryPart.Course => [ChangeKind.RecordingChosen, ChangeKind.RecordingAdded, ChangeKind.WordAllowed, ChangeKind.TopicAdded, ChangeKind.TopicChanged, .. StoredChange.LineKinds],
        HistoryPart.People => [ChangeKind.RoleGiven, ChangeKind.RoleTaken, ChangeKind.SignedOut],
        HistoryPart.Releases => [],
        null => Enum.GetValues<ChangeKind>(),
        _ => throw new UnreachableException($"No part {part}"),
    };

    /// <summary>When something happened last, before this time.</summary>
    private async Task<DateTimeOffset?> FindLastAsync(
        HistoryPart? part, DateTimeOffset before, CancellationToken cancellationToken)
    {
        var kinds = KindsOf(part);
        var change = await database.Changes
            .Where(row => row.At < before && kinds.Contains(row.Kind))
            .MaxAsync(row => (DateTimeOffset?)row.At, cancellationToken);
        var check = part is null or HistoryPart.Course
            ? await LastingChecks().Where(row => row.At < before).MaxAsync(row => (DateTimeOffset?)row.At, cancellationToken)
            : null;
        var release = part is null or HistoryPart.Releases
            ? await database.Activations.Where(row => row.ActivatedAt < before)
                .MaxAsync(row => (DateTimeOffset?)row.ActivatedAt, cancellationToken)
            : null;
        return new[] { change, check, release }.Max();
    }

    private async Task<IEnumerable<HistoryEntry>> ReadChangesAsync(
        HistoryPart? part,
        DateTimeOffset from,
        DateTimeOffset before,
        Dictionary<Guid, string> names,
        Dictionary<string, string> topics,
        LiveLines course,
        string[] search,
        CancellationToken cancellationToken)
    {
        var kinds = KindsOf(part);
        var changes = await database.Changes.AsNoTracking()
            .Where(row => row.At >= from && row.At < before && kinds.Contains(row.Kind))
            .OrderByDescending(row => row.Id)
            .ToListAsync(cancellationToken);
        var hashes = changes.Where(row => row.Kind is ChangeKind.RecordingChosen or ChangeKind.RecordingAdded)
            .SelectMany(row => new[] { StoredChange.ValueOf(row.Before, "hash"), StoredChange.ValueOf(row.After, "hash") })
            .Distinct().ToList();
        var recordings = await database.Recordings.AsNoTracking()
            .Where(row => hashes.Contains(row.Hash))
            .ToDictionaryAsync(row => row.Hash, row => row.ToRecording(), cancellationToken);
        return
            from change in changes
            let who = change.By is { } learner ? names.GetValueOrDefault(learner) : null
            let entry = ToEntry(change, who)
            let line = course.ByText.GetValueOrDefault(change.Subject) ?? course.ById.GetValueOrDefault(change.Subject)
            let changed = entry.Changes?.SelectMany(field => new[] { field.Before, field.After }) ?? []
            where Matches(search, [who, entry.IsWithClaude ? "Claude" : null, entry.About, line?.Translation, line?.Topic, line?.TopicTranslation, .. changed])
            select entry;

        HistoryEntry ToEntry(StoredChange change, string? by)
        {
            var entry = new HistoryEntry(KindOf(change.Kind), change.At, by, IsByServer: change.By is null)
            {
                IsWithClaude = change.KeyId is not null,
            };
            return change.Kind switch
            {
                ChangeKind.RecordingChosen or ChangeKind.RecordingAdded => entry with
                {
                    About = course.ByText.GetValueOrDefault(change.Subject)?.Text ?? change.Subject,
                    RecordingBefore = recordings.GetValueOrDefault(StoredChange.ValueOf(change.Before, "hash") ?? Nothing),
                    RecordingAfter = recordings.GetValueOrDefault(StoredChange.ValueOf(change.After, "hash") ?? Nothing),
                    IsInTalks = change.ReadVoiceInTalks() is not null,
                },
                ChangeKind.WordAllowed => entry with { About = change.Subject },
                ChangeKind.TopicAdded or ChangeKind.TopicChanged => entry with
                {
                    About = topics.GetValueOrDefault(change.Subject, change.Subject),
                    TopicId = change.Subject,
                    Changes = change.ReadTopicChanges(id => topics.GetValueOrDefault(id, id)),
                },
                _ when StoredChange.LineKinds.Contains(change.Kind) => entry with
                {
                    About = change.ReadLineText() ?? change.Subject,
                    LineId = change.Subject,
                    Changes = change.ReadFieldChanges(),
                },
                _ => entry with
                {
                    About = names.GetValueOrDefault(Guid.Parse(change.Subject)),
                    RoleBefore = RoleOf(change.Before),
                    RoleAfter = RoleOf(change.After),
                },
            };
        }
    }

    private async Task<IEnumerable<HistoryEntry>> ReadChecksAsync(
        DateTimeOffset from,
        DateTimeOffset before,
        TimeZoneInfo zone,
        Dictionary<Guid, string> names,
        LiveLines course,
        string[] search,
        CancellationToken cancellationToken)
    {
        var checks = await LastingChecks()
            .Where(row => row.At >= from && row.At < before)
            .Select(row => new { row.By, row.At, row.LineId })
            .ToListAsync(cancellationToken);
        return
            from check in checks
            let who = names.GetValueOrDefault(check.By)
            let line = course.ById.GetValueOrDefault(check.LineId)
            where Matches(search, who, line?.Text, line?.Translation, line?.Topic, line?.TopicTranslation)
            group (check.At, check.LineId, line?.Topic) by (check.By, line?.TopicId, DayOf(check.At, zone)) into day
            select new HistoryEntry(
                HistoryKind.LinesChecked, day.Max(check => check.At), names.GetValueOrDefault(day.Key.By), IsByServer: false)
            {
                About = day.First().Topic,
                Lines = day.Select(check => check.LineId).Distinct().Count(),
            };
    }

    private async Task<IEnumerable<HistoryEntry>> ReadReleasesAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        Dictionary<Guid, string> names,
        string[] search,
        CancellationToken cancellationToken) =>
        (await (
            from activation in database.Activations
            where activation.ActivatedAt >= start && activation.ActivatedAt < end
            join each in database.ReleaseSources on activation.ReleaseNumber equals each.ReleaseNumber into sources
            from source in sources.DefaultIfEmpty()
            orderby activation.Id descending
            select new
            {
                activation.ReleaseNumber,
                At = activation.ActivatedAt,
                By = activation.ActivatedBy,
                Note = source == null ? null : source.Note,
                IsFirst = !database.Activations.Any(row =>
                    row.ReleaseNumber == activation.ReleaseNumber && row.Id < activation.Id),
            }).ToListAsync(cancellationToken))
        .Select(row => new HistoryEntry(
            row.IsFirst ? HistoryKind.ReleaseMadeLive : HistoryKind.WentBackToRelease,
            row.At,
            row.By is { } by ? names.GetValueOrDefault(by) : null,
            IsByServer: row.By is null)
        {
            Release = row.ReleaseNumber,
            Note = row.IsFirst ? row.Note : null,
        })
        .Where(entry => Matches(search, entry.By, entry.Note));

    private IQueryable<StoredCheck> LastingChecks() => database.Checks.AsNoTracking().Where(check =>
        !database.ChecksTakenBack.Any(undone => undone.CheckId == check.Id && undone.By == check.By));

    private async Task<LiveLines> ReadCourseAsync(CancellationToken cancellationToken)
    {
        if (await releases.FindLiveAsync(cancellationToken) is not { } live
            || await releases.FindAsync(live.Number, cancellationToken) is not { } release)
        {
            return new LiveLines([], []);
        }

        var lines = (
            from level in release.Course.Levels
            from topic in level.Topics
            from line in release.Course.LinesOf(release.Course.FindTopic(topic.Id)!)
            select (Line: line, Live: new LiveLine(
                line.Id,
                line.Content.ToWrittenText(),
                line.Content.Translation,
                topic.Id,
                topic.Name,
                topic.Translation))).ToList();
        return new LiveLines(
            [.. lines.Select(each => each.Live)],
            [
                .. from each in lines
                   where each.Line.Content is Talk
                   from turn in ((Talk)each.Line.Content).Turns
                   select each.Live with { Text = turn.Text, Translation = turn.Translation },
            ]);
    }

    /// <summary>Whether each word is in one of the texts. Capitals and accents don't matter.</summary>
    private static bool Matches(string[] search, params IEnumerable<string?> texts)
    {
        const CompareOptions loosely = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var all = string.Join('\n', texts);
        return search.All(word => CultureInfo.InvariantCulture.CompareInfo.IndexOf(all, word, loosely) >= 0);
    }

    private static HistoryKind KindOf(ChangeKind kind) => kind switch
    {
        ChangeKind.RoleGiven => HistoryKind.RoleGiven,
        ChangeKind.RoleTaken => HistoryKind.RoleTaken,
        ChangeKind.SignedOut => HistoryKind.SignedOut,
        ChangeKind.RecordingChosen => HistoryKind.RecordingChosen,
        ChangeKind.RecordingAdded => HistoryKind.RecordingAdded,
        ChangeKind.LineAdded => HistoryKind.LineAdded,
        ChangeKind.LineChanged => HistoryKind.LineChanged,
        ChangeKind.LineTakenOut => HistoryKind.LineTakenOut,
        ChangeKind.LineBroughtBack => HistoryKind.LineBroughtBack,
        ChangeKind.WordAllowed => HistoryKind.WordAllowed,
        ChangeKind.TopicAdded => HistoryKind.TopicAdded,
        ChangeKind.TopicChanged => HistoryKind.TopicChanged,
        _ => throw new UnreachableException($"The history can't show {kind}"),
    };

    private static Role? RoleOf(string? json) =>
        Enum.TryParse<Role>(StoredChange.ValueOf(json, "role"), out var role) ? role : null;

    private sealed record LiveLine(
        string Id, string Text, string Translation, string TopicId, string Topic, string TopicTranslation);

    /// <summary>What learners have now. An older text is still found by what was said, but without its English.</summary>
    /// <param name="turns">What the people in talks say. Each has a recording of its own.</param>
    private sealed class LiveLines(IReadOnlyList<LiveLine> lines, IReadOnlyList<LiveLine> turns)
    {
        // A line can be in more than one topic, and two lines can have the same text. The first one counts.
        public Dictionary<string, LiveLine> ById { get; } =
            lines.DistinctBy(line => line.Id).ToDictionary(line => line.Id);

        public Dictionary<string, LiveLine> ByText { get; } =
            lines.Concat(turns).DistinctBy(line => SpokenText.KeyOf(line.Text)).ToDictionary(line => SpokenText.KeyOf(line.Text));
    }
}
