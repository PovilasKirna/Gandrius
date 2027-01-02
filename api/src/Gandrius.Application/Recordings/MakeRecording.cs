using Microsoft.Extensions.Logging;

namespace Gandrius.Application.Recordings;

/// <summary>
/// Has a line read aloud, and keeps the sound beside the earlier ones. Each time costs credits, so it never tries again by
/// itself, and an order that comes twice is made once.
/// </summary>
public sealed partial class MakeRecording(
    IRecordingOrderStore orders,
    ISpeechMaker voices,
    ISentenceCutter cutter,
    IRecordingFiles files,
    TimeProvider clock,
    ILogger<MakeRecording> logger)
{
    /// <summary>False without the keys for ElevenLabs and the store.</summary>
    public bool IsPossible => voices.CanMake && files.CanSave;

    /// <param name="by">Whose account it is.</param>
    /// <param name="cancellationToken">Only until it's ordered. After that it's paid, so it's also finished.</param>
    /// <returns>Null without the keys, unless it was ordered while they were there.</returns>
    public async Task<OrderedRecording?> ExecuteAsync(RecordingOrder order, Guid by, CancellationToken cancellationToken)
    {
        if (!IsPossible)
        {
            return await orders.FindAsync(order.Id, cancellationToken) is { } earlier
                ? earlier.AsOf(clock.GetUtcNow())
                : null;
        }

        if (await orders.AddAsync(order, by, clock.GetUtcNow(), cancellationToken))
        {
            await MakeAsync(order);
        }

        var ordered = await orders.FindAsync(order.Id, CancellationToken.None)
            ?? throw new InvalidOperationException($"The order {order.Id} is missing");
        return ordered.AsOf(clock.GetUtcNow());
    }

    /// <summary>Makes what was just written down, and notes what became of it. It's paid, so it can't be cancelled.</summary>
    public async Task MakeAsync(RecordingOrder order)
    {
        var credits = 0;
        try
        {
            var speech = await voices.ReadAsync(order.Reads, order.Voice, CancellationToken.None);
            credits = speech.Credits;
            var sound = order.Way is RecordingWay.WordsBefore ? cutter.KeepLast(speech.Mp3, order.Sentences) : speech.Mp3;
            if (sound is null)
            {
                await NoteAsync(RecordingProblem.NotCut);
                return;
            }

            var file = new RecordingFile(sound.Value);
            await files.SaveAsync(file, CancellationToken.None);
            await orders.NoteMadeAsync(
                order.Id, order.ToRecording(file.Hash), credits, clock.GetUtcNow(), CancellationToken.None);
        }
        catch (SpeechNotMadeException error)
        {
            LogNotRead(error, order.Id);
            credits = error.Problem is SpeechProblem.NoAnswer ? order.Credits : 0;
            await NoteAsync(error.Problem switch
            {
                SpeechProblem.NoCredits => RecordingProblem.NoCredits,
                SpeechProblem.Refused => RecordingProblem.Refused,
                _ => RecordingProblem.NoAnswer,
            });
        }
        catch (RecordingNotSavedException error)
        {
            LogNotSaved(error, order.Id);
            await NoteAsync(RecordingProblem.NotSaved);
        }

        Task NoteAsync(RecordingProblem problem) =>
            orders.NoteProblemAsync(order.Id, problem, credits, clock.GetUtcNow(), CancellationToken.None);
    }

    [LoggerMessage(LogLevel.Warning, "The order {Order} wasn't read")]
    private partial void LogNotRead(Exception error, Guid order);

    [LoggerMessage(LogLevel.Error, "The order {Order} was paid, but not saved")]
    private partial void LogNotSaved(Exception error, Guid order);
}
