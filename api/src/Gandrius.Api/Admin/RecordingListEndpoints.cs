using System.ComponentModel;
using Gandrius.Api.Recordings;
using Gandrius.Application.Admin;
using Gandrius.Application.Recordings;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Gandrius.Api.Admin;

internal static class RecordingListEndpoints
{
    /// <summary>Making many recordings while the page is closed. See docs/design/making-many-recordings.md.</summary>
    public static void MapRecordingLists(this IEndpointRouteBuilder admin)
    {
        var lists = admin.MapGroup("/recordings/lists");
        lists.MapPost("", StartAsync)
            .Needs(Right.MakeRecordings)
            .WithName("StartRecordingList")
            .WithSummary("Has many lines read aloud, one after the other, which costs credits. Learners don't hear them yet.")
            .WithDescription("Sending the same id again never pays again. It says how far the first one is. "
                + "A 409 has the other list that's being made, and nothing of this one is ordered.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        lists.MapGet("/latest", GetLatestAsync)
            .Needs(Right.MakeRecordings)
            .WithName("GetLatestRecordingList")
            .WithSummary("The list that was begun last, finished or not. A 204 when there never was one.");
        lists.MapGet("/{id:guid}", GetAsync)
            .Needs(Right.MakeRecordings)
            .WithName("GetRecordingList")
            .WithSummary("How far a list is, and what became of its lines.");
        lists.MapPost("/{id:guid}/stop", StopAsync)
            .Needs(Right.MakeRecordings)
            .WithName("StopRecordingList")
            .WithSummary("Stops a list. The line that's being made is still finished, because it's paid. Safe to repeat.");
    }

    private static async Task<Results<Ok<RecordingListResponse>, Conflict<RecordingListResponse>, ProblemHttpResult>> StartAsync(
        RecordingListRequest request,
        HttpContext context,
        MakeRecording make,
        IOrderListStore lists,
        NextRun run,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var me = context.ReadMember().LearnerId;
        if (await lists.FindAsync(request.Id, clock.GetUtcNow(), cancellationToken) is null)
        {
            if (Read(request, me, out var list) is { } problem)
            {
                return Refuse(problem);
            }

            if (!make.IsPossible)
            {
                return TypedResults.Problem(
                    "The keys for ElevenLabs and the store aren't set.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var counts = await lists.AddAsync(list, clock.GetUtcNow(), cancellationToken);
            if (counts is not { } id)
            {
                return Refuse("One of the recordings was ordered before.");
            }

            if (id != request.Id)
            {
                return TypedResults.Conflict(
                    RecordingListResponse.From((await lists.FindAsync(id, clock.GetUtcNow(), cancellationToken))!, me));
            }
        }

        // It's saved, so from here on it goes on without the page. Another run that has it already isn't disturbed.
        var saved = (await lists.FindAsync(request.Id, clock.GetUtcNow(), CancellationToken.None))!;
        if (saved.End is null)
        {
            await run.StartAsync(context.Request);
        }

        return TypedResults.Ok(RecordingListResponse.From(saved, me));
    }

    private static async Task<Results<Ok<RecordingListResponse>, NoContent>> GetLatestAsync(
        HttpContext context, IOrderListStore lists, TimeProvider clock, CancellationToken cancellationToken) =>
        await lists.FindLatestAsync(clock.GetUtcNow(), cancellationToken) is { } latest
            ? TypedResults.Ok(RecordingListResponse.From(latest, context.ReadMember().LearnerId))
            : TypedResults.NoContent();

    private static async Task<Results<Ok<RecordingListLines>, NotFound>> GetAsync(
        Guid id,
        HttpContext context,
        IOrderListStore lists,
        TimeProvider clock,
        CancellationToken cancellationToken,
        [Description("Only the lines after this number, and those whose answer came so late that they counted as lost.")] int after = 0)
    {
        // In this order. Otherwise it could say that the list has ended, and leave out the last line.
        var now = clock.GetUtcNow();
        if (await lists.FindAsync(id, now, cancellationToken) is not { } list)
        {
            return TypedResults.NotFound();
        }

        var made = await lists.ListMadeAsync(id, after, now, cancellationToken);
        return TypedResults.Ok(new RecordingListLines(
            RecordingListResponse.From(list, context.ReadMember().LearnerId),
            [.. made.Select(line => new RecordingListLine(line.Number, line.Text, line.Voice, line.Recording, line.Problem))]));
    }

    private static async Task<NoContent> StopAsync(
        Guid id, HttpContext context, IOrderListStore lists, TimeProvider clock, CancellationToken cancellationToken)
    {
        await lists.StopAsync(id, context.ReadMember().LearnerId, clock.GetUtcNow(), cancellationToken);
        return TypedResults.NoContent();
    }

    /// <returns>What's wrong with it, or null.</returns>
    private static string? Read(RecordingListRequest request, Guid me, out OrderList list)
    {
        var orders = request.Lines
            .Select(line => line is null
                ? null
                : RecordingOrder.Read(line.Id, line.Text, line.Voice, line.Way, line.Reads, line.Meaning))
            .OfType<RecordingOrder>()
            .ToList();
        list = new OrderList(request.Id, me, orders);
        if (request.Id == Guid.Empty || request.Lines.Count == 0)
        {
            return "A list needs an id and a line.";
        }

        if (orders.Count < request.Lines.Count)
        {
            return "What the voice reads doesn't fit the text and the way.";
        }

        if (orders.DistinctBy(order => order.Id).Count() < orders.Count)
        {
            return "Each line needs an id of its own.";
        }

        if (list.Credits > OrderList.MaxCredits)
        {
            return $"A list can cost at most {OrderList.MaxCredits} credits, and this one costs {list.Credits}.";
        }

        return list.Credits == request.Credits ? null : $"It costs {list.Credits} credits, not {request.Credits}.";
    }

    private static ProblemHttpResult Refuse(string detail) =>
        TypedResults.Problem(detail, statusCode: StatusCodes.Status400BadRequest);
}

internal sealed record RecordingListRequest(
    [property: Description("Made by the browser for each press of the button.")] Guid Id,
    [property: Description("The price of all lines that was on the button. Another one is refused.")] int Credits,
    [property: Description("In the order in which they're made.")] IReadOnlyList<ListedLine> Lines);

internal sealed record ListedLine(
    [property: Description("Made by the browser for each line.")] Guid Id,
    [property: Description("Of the line, as it's written or as the recordings have it.")] string Text,
    Voice Voice,
    RecordingWay Way,
    [property: Description("What the voice reads, such as \"Čia yra kava. Kava.\"")] string Reads,
    [property: Description("What it means in English, for a sentence.")] string? Meaning = null);

internal sealed record RecordingListResponse(
    Guid Id,
    [property: Description("Who began it. Null when their account was erased.")] string? By,
    bool IsMine,
    DateTimeOffset At,
    [property: Description("How many there are in all.")] int Lines,
    int Made,
    [property: Description("Those that had their turn, but have no recording.")] int Failed,
    [property: Description("Someone stopped it, but a line is still being made.")] bool IsStopping,
    [property: Description("Why nothing more is made. Null while it isn't finished.")] OrderListEnd? End)
{
    public static RecordingListResponse From(OrderListProgress list, Guid me) => new(
        list.Id, list.Name, list.By == me, list.At, list.Lines, list.Made, list.Failed, list.IsStopping, list.End);
}

internal sealed record RecordingListLines(
    RecordingListResponse List,
    [property: Description("Those that had their turn, in order. The one that's being made isn't there yet.")]
    IReadOnlyList<RecordingListLine> Lines);

internal sealed record RecordingListLine(
    int Number,
    [property: Description("As the recordings have it.")] string Text,
    Voice Voice,
    [property: Description("Null when something went wrong.")] Recording? Recording,
    RecordingProblem? Problem);
