using System.ComponentModel;
using System.Text.RegularExpressions;
using Gandrius.Application.Course;
using Gandrius.Application.Recordings;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Gandrius.Api.Claude;

/// <summary>Adds a recording that Claude has as a file. Claude can't hear it, so a person still chooses it.</summary>
internal sealed partial class AddSoundTool(
    IHttpContextAccessor http,
    CompareDraft compare,
    ReadChecks checks,
    IRecordingChoices choices,
    IRecordingFiles files,
    SoundTicket tickets)
{
    [McpServerTool(Name = "add_sound", Title = "Add a recording from a file", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description(
        "Adds a recording of a text, such as one joined from the good parts of two others. It costs nothing. "
        + "The answer has an \"address\" on the website, which takes only this file and ends after ten minutes. "
        + "Send the file there, as in: curl --upload-file joined.mp3 https://<website><address>. It's only added after that. "
        + "\"isThere\" means that the text has it already, and there's nothing to send. "
        + "It's then the newest recording of the text, and learners don't hear it until a person has listened to it and chosen it in the panel. "
        + "It has to be an mp3 with 44,100 samples a second, of at most 30 seconds and 500,000 bytes, and has to say the text and nothing else.")]
    public async Task<SoundToSend> AddSoundAsync(
        [Description("\"lt\" from get_sounds. All lines with the same words share it.")] string text,
        [Description("Whose voice it is. A line of a talk only plays recordings in the voice of who says it.")] Voice voice,
        [Description("The SHA-256 of the file, as 64 small hexadecimal digits.")] string sha256,
        [Description("What it was made from, in English, for the person who listens to it. Such as: \"Kokios\" from one recording, the rest from another. At most 200 letters.")]
        string madeFrom,
        CancellationToken cancellationToken)
    {
        madeFrom = madeFrom.Trim();
        if (!Hash().IsMatch(sha256))
        {
            throw new McpException("Nothing was done. \"sha256\" has 64 small hexadecimal digits.");
        }

        if (madeFrom.Length is 0 or > AddRecording.MaxLetters || madeFrom.Any(char.IsControl))
        {
            throw new McpException($"Nothing was done. \"madeFrom\" is one line with at most {AddRecording.MaxLetters} letters.");
        }

        if (!files.CanSave)
        {
            throw new McpException("Nothing was done. The store for recordings isn't set up here.");
        }

        var key = SpokenText.KeyOf(text);
        if (!await IsPlayedAsync(key, voice, cancellationToken))
        {
            throw new McpException(
                "Nothing was done. No line of the course plays this text in this voice. get_sounds has the texts, and \"inTalksBy\" the voice.");
        }

        var all = await choices.ListAllAsync(cancellationToken);
        if (all.SelectMany(each => each).FirstOrDefault(one => one.Recording.Hash == sha256)?.Recording is { } known)
        {
            return (known.Text, known.Voice) == (key, voice)
                ? new SoundToSend(IsThere: true, Address: null)
                : throw new McpException($"Nothing was done. This file is the recording of \"{known.Text}\" by {known.Voice}.");
        }

        var recording = new Recording(key, sha256, voice, RecordingWay.Alone);
        var ticket = tickets.Write(new SentRecording(recording, madeFrom, http.HttpContext!.ReadAuthor()));
        return new SoundToSend(IsThere: false, SoundUpload.AddressOf(ticket));
    }

    private async Task<bool> IsPlayedAsync(string key, Voice voice, CancellationToken cancellationToken)
    {
        var lines = (await compare.ExecuteAsync(cancellationToken)).Lines.Where(line => line.Written.TakenOutAt is null).ToList();
        var said = await checks.ExecuteAsync(lines, cancellationToken);
        return lines.SelectMany(said.TextsOf)
            .Any(played => played.Place.Text == key && (played.Place.InTalksBy ?? voice) == voice);
    }

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex Hash();
}

/// <param name="Address">Where the file goes. Null when it's there already.</param>
internal sealed record SoundToSend(bool IsThere, string? Address);
