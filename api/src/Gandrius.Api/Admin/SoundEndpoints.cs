using System.ComponentModel;
using Gandrius.Application.Admin;
using Gandrius.Application.Recordings;
using Gandrius.Domain.Course;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Gandrius.Api.Admin;

internal static class SoundEndpoints
{
    /// <summary>Making new recordings, and choosing the one that learners hear.</summary>
    public static void MapSounds(this IEndpointRouteBuilder admin)
    {
        admin.MapGet("/recordings", GetRecordingsOfAsync)
            .Needs(Right.MakeRecordings)
            .WithName("GetRecordingsOf")
            .WithSummary("Every recording that a text can play, the newest first.")
            .ProducesProblem(StatusCodes.Status400BadRequest);
        admin.MapPost("/recordings", MakeAsync)
            .Needs(Right.MakeRecordings)
            .WithName("MakeRecording")
            .WithSummary("Has a line read aloud, which costs credits. Learners don't hear it yet.")
            .WithDescription("Sending the same id again never pays again. It says what became of the first one.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        admin.MapGet("/recordings/credits", GetCreditsAsync)
            .Needs(Right.MakeRecordings)
            .WithName("GetCredits")
            .WithSummary("Whether recordings can be made, and what they have cost this month.");
        admin.MapPut("/spoken", ChooseAsync)
            .Needs(Right.MakeRecordings)
            .WithName("ChooseRecording")
            .WithSummary("Lets a text play another of its recordings. Learners hear it the next time they open the app.")
            .ProducesProblem(StatusCodes.Status400BadRequest);
    }

    private static async Task<Results<Ok<IEnumerable<RecordingOfText>>, ProblemHttpResult>> GetRecordingsOfAsync(
        string text,
        [Description("Only what the lines of talks with this voice can play, such as rima.")] string? inTalksBy,
        IRecordingChoices recordings,
        CancellationToken cancellationToken)
    {
        Voice? voice = null;
        if (inTalksBy is not null)
        {
            // From an address, the framework reads only names with the capitals of the code.
            if (!Enum.TryParse<Voice>(inTalksBy, ignoreCase: true, out var read) || !Enum.IsDefined(read))
            {
                return Refuse($"There's no voice {inTalksBy}.");
            }

            voice = read;
        }

        var kept = await recordings.ListAsync(new SoundPlace(SpokenText.KeyOf(text), voice), cancellationToken);
        return TypedResults.Ok(kept.Select(one => new RecordingOfText(one.Recording, one.AddedAt, one.IsSpoken, one.Reads, one.MadeFrom)));
    }

    private static async Task<Results<Ok<RecordingMade>, ProblemHttpResult>> MakeAsync(
        RecordingRequest request, HttpContext context, MakeRecording make, CancellationToken cancellationToken)
    {
        if (RecordingOrder.Read(request.Id, request.Text, request.Voice, request.Way, request.Reads, request.Meaning)
            is not { } order)
        {
            return Refuse("What the voice reads doesn't fit the text and the way.");
        }

        if (order.Credits != request.Credits)
        {
            return Refuse($"It costs {order.Credits} credits, not {request.Credits}.");
        }

        if (await make.ExecuteAsync(order, context.ReadMember().LearnerId, cancellationToken) is { } ordered)
        {
            return TypedResults.Ok(new RecordingMade(ordered.Recording, ordered.Problem, ordered.Credits));
        }

        return make.IsPossible
            ? Refuse("A line of a list has this id.")
            : TypedResults.Problem(
                "The keys for ElevenLabs and the store aren't set.", statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<Ok<CreditsUsed>> GetCreditsAsync(
        MakeRecording make, IRecordingOrderStore orders, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var used = await orders.CountCreditsAsync(
            new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero), cancellationToken);
        return TypedResults.Ok(new CreditsUsed(
            make.IsPossible, [.. used.Select(one => new CreditsUsedBy(one.Name, one.Credits))]));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ChooseAsync(
        ChoiceRequest request,
        HttpContext context,
        IRecordingChoices recordings,
        TimeProvider clock,
        CancellationToken cancellationToken) =>
        CourseId.IsValid(request.LineId)
        && await recordings.ChooseAsync(
            new SoundPlace(SpokenText.KeyOf(request.Text), request.InTalksBy),
            request.Hash,
            request.LineId,
            context.ReadMember().LearnerId,
            clock.GetUtcNow(),
            cancellationToken)
            ? TypedResults.NoContent()
            : Refuse("The text can't play such a recording.");

    private static ProblemHttpResult Refuse(string detail) =>
        TypedResults.Problem(detail, statusCode: StatusCodes.Status400BadRequest);
}

internal sealed record RecordingOfText(
    Recording Recording,
    [property: Description("When it was made. For one with a number, only when it came into the database.")] DateTimeOffset AddedAt,
    [property: Description("Whether learners hear it now.")] bool IsSpoken,
    [property: Description("What was typed for the voice to read. Null when it wasn't made in the panel.")] string? Reads,
    [property: Description("For one that came as a file, what Claude made it from.")] string? MadeFrom);

internal sealed record RecordingRequest(
    [property: Description("Made by the browser for each press of the button.")] Guid Id,
    [property: Description("Of the line, as it's written or as the recordings have it.")] string Text,
    Voice Voice,
    RecordingWay Way,
    [property: Description("What the voice reads, such as \"Čia yra kava. Kava.\"")] string Reads,
    [property: Description("The price that was on the button. Another one is refused.")] int Credits,
    [property: Description("What it means in English, for a sentence.")] string? Meaning = null);

internal sealed record RecordingMade(
    Recording? Recording,
    [property: Description("Why there's none. Without a recording and a problem, it's still being made.")] RecordingProblem? Problem,
    [property: Description("What it cost.")] int Credits);

internal sealed record CreditsUsed(
    [property: Description("False without the keys for ElevenLabs and the store.")] bool CanMake,
    [property: Description("Since the first of the month, the most first.")] IReadOnlyList<CreditsUsedBy> Used);

internal sealed record CreditsUsedBy(
    [property: Description("Null when their account was erased.")] string? Name, int Credits);

internal sealed record ChoiceRequest(
    [property: Description("The line on the screen.")] string LineId,
    string Text,
    string Hash,
    [property: Description("When it's for the lines of talks with this voice, and for nothing else.")] Voice? InTalksBy = null);
