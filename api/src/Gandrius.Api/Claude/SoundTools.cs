using System.ComponentModel;
using Gandrius.Application.Checks;
using Gandrius.Application.Course;
using Gandrius.Application.Recordings;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Gandrius.Api.Claude;

/// <summary>What people said about the recordings. Claude can't hear them, so it only reads.</summary>
internal sealed class SoundTools(CompareDraft compare, ReadChecks checks, ICheckStore store, IRecordingChoices choices)
{
    private const int MostAtOnce = 200;

    [McpServerTool(Name = "get_sounds", Title = "See what people said about the recordings", ReadOnly = true, OpenWorld = false)]
    [Description(
        "The texts of the course with their recordings, in the order of the path. \"show\" says which ones. "
        + "wrong: what learners hear sounds wrong, or the newest one does that could take its place. It's the list \"Sounds wrong\" in the panel. "
        + "ever-wrong: any recording of the text was ever said to sound wrong, also when it was found right since, or another one is played now. "
        + "right: what learners hear sounds right. not-checked: there's one to listen to, and nobody has said anything about it. "
        + "silent: learners hear nothing. "
        + "Lines with the same words share their recordings, so a text has \"lines\" with all of them. "
        + "\"inTalksBy\" is there for a line of a talk, which only plays recordings in that voice. "
        + "\"recordings\" has every one that's kept, the newest first. \"isPlayed\" is the one that learners hear, and those before it are newer and wait for a person. "
        + "\"way\" is how it was made: alone, list (cut out of a list of words), words-before (cut out from behind a sentence) or sentence (the whole sentence in \"says\" is heard). "
        + "\"reads\" is exactly what a person typed for the voice, such as capitals for the stress. It's left out when the recording wasn't made in the panel. "
        + "\"madeFrom\" is what you said about a file that you added. "
        + "\"check\" is right, wrong, or nothing yet, with the person's \"note\". \"earlierWrong\" has each other time that someone said it sounds wrong. Choosing a recording counts as right too. "
        + "The sound is at /recordings/<hash>.mp3 on the website. \"count\" is how many texts there are, and \"next\" is the \"from\" for the rest.")]
    public async Task<SoundList> GetSoundsAsync(
        SoundsToShow show,
        [Description("From get_course. Without it, every topic.")] string? topicId = null,
        [Description("From 1 to 7. Without it, every level.")] int? level = null,
        [Description("The first text to show, from 1. An answer has at most 200.")] int from = 1,
        CancellationToken cancellationToken = default)
    {
        var compared = await compare.ExecuteAsync(cancellationToken);
        var topics = compared.Draft.Topics
            .Where(topic => (topicId is null || topic.Id == topicId) && (level is null || topic.LevelNumber == level))
            .Select(topic => topic.Id).ToHashSet();
        if (topics.Count == 0)
        {
            throw new McpException("There's no such topic or level. get_course has them.");
        }

        var said = await checks.ExecuteAsync(compared.Lines, cancellationToken);
        var wrong = (await store.ListWrongSoundsAsync(cancellationToken)).ToLookup(check => check.Hash);
        var kept = await choices.ListAllAsync(cancellationToken);
        var texts = compared.Lines.Where(line => line.Written.TakenOutAt is null)
            .SelectMany(line => said.TextsOf(line).Select(text => (Line: line.Written, Text: text)))
            .GroupBy(each => each.Text.Place)
            .Where(same => same.Any(each => topics.Contains(each.Line.TopicId)))
            .Select(same => (
                same.First().Text,
                Lines: same.Select(each => new LineOfSound(each.Line.Id, each.Line.TopicId)).Distinct().ToList(),
                Recordings: kept[same.Key.Text].Where(one => CanBePlayed(one.Recording, same.Key)).ToList()))
            .Where(each => IsShown(show, each.Text, each.Recordings, said, wrong))
            .ToList();
        var skipped = Math.Max(from, 1) - 1;
        return new SoundList(
            texts.Count,
            texts.Count > skipped + MostAtOnce ? skipped + MostAtOnce + 1 : null,
            [
                .. texts.Skip(skipped).Take(MostAtOnce).Select(each => new TextWithSounds(
                    each.Text.Lt,
                    each.Text.En,
                    each.Text.Place.InTalksBy,
                    each.Lines,
                    [.. each.Recordings.Select(one => SoundDetails.Of(one, each.Text, said, wrong))])),
            ]);
    }

    /// <summary>One that says more could give away another line of a talk.</summary>
    private static bool CanBePlayed(Recording recording, SoundPlace place) =>
        place.InTalksBy is null || (recording.Voice == place.InTalksBy && !recording.SaysMoreThanItsText());

    private static bool IsShown(
        SoundsToShow show, PlayedText text, IReadOnlyList<KeptRecording> recordings, LineChecks said, ILookup<string, Check> wrong)
    {
        var played = said.OfSound(text.Recording);
        // What the panel lets people listen to. The same as heardIn in web/src/admin/checkbook.ts.
        var heard = text.Newest is not null && (text.Recording is null || played is { IsRight: false }) ? text.Newest : text.Recording;
        return show switch
        {
            SoundsToShow.Wrong => played is { IsRight: false } || said.OfSound(heard) is { IsRight: false },
            SoundsToShow.EverWrong => recordings.Any(one => wrong.Contains(one.Recording.Hash)),
            SoundsToShow.Right => played is { IsRight: true },
            SoundsToShow.NotChecked => heard is not null && said.OfSound(heard) is null,
            SoundsToShow.Silent => text.Recording is null,
            _ => throw new ArgumentOutOfRangeException(nameof(show), show, null),
        };
    }
}

internal enum SoundsToShow
{
    Wrong,
    EverWrong,
    Right,
    NotChecked,
    Silent,
}

/// <param name="Next">Null when these are the last ones.</param>
internal sealed record SoundList(int Count, int? Next, IReadOnlyList<TextWithSounds> Texts);

internal sealed record TextWithSounds(
    string Lt, string En, Voice? InTalksBy, IReadOnlyList<LineOfSound> Lines, IReadOnlyList<SoundDetails> Recordings);

internal sealed record LineOfSound(string Id, string TopicId);

/// <param name="MadeFrom">For one that came as a file.</param>
/// <param name="IsPlayed">True or left out.</param>
/// <param name="Says">What it says, when that's more than the text.</param>
/// <param name="Reads">What was typed for the voice to read.</param>
/// <param name="AddedAt">When it was made, or for the first ones, when they came into the database.</param>
/// <param name="CheckedAt">When that was said.</param>
/// <param name="EarlierWrong">Apart from the check that counts, the newest first. Null without any.</param>
internal sealed record SoundDetails(
    string Hash,
    Voice Voice,
    RecordingWay Way,
    string? Says,
    string? Reads,
    string? MadeFrom,
    bool? IsPlayed,
    DateTimeOffset AddedAt,
    string? Check,
    string? Note,
    DateTimeOffset? CheckedAt,
    IReadOnlyList<WrongSound>? EarlierWrong)
{
    public static SoundDetails Of(KeptRecording kept, PlayedText text, LineChecks said, ILookup<string, Check> wrong)
    {
        var (recording, check) = (kept.Recording, said.OfSound(kept.Recording));
        var earlier = wrong[recording.Hash].Where(each => each.Id != check?.Id)
            .Select(each => new WrongSound(each.Note?.Value, each.At)).ToList();
        return new SoundDetails(
            recording.Hash,
            recording.Voice,
            recording.Way,
            recording.Says,
            kept.Reads,
            kept.MadeFrom,
            recording.Hash == text.Recording?.Hash ? true : null,
            kept.AddedAt,
            check.InWords(),
            check?.Note?.Value,
            check?.At,
            earlier.Count == 0 ? null : earlier);
    }
}

internal sealed record WrongSound(string? Note, DateTimeOffset CheckedAt);
