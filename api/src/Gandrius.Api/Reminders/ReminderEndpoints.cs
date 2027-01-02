using System.Buffers.Text;
using Gandrius.Api.Hosting;
using Gandrius.Application.Emails;
using Gandrius.Application.Reminders;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Gandrius.Api.Reminders;

/// <summary>For Vercel's schedule, and for people who come from an email or switch one off. See docs/design/reminders.md.</summary>
internal static partial class ReminderEndpoints
{
    private const string Off = "/off/{key}/{kind}";

    public static void MapReminders(this IEndpointRouteBuilder routes)
    {
        var emails = routes.MapGroup("/emails").WithTags("Emails");
        emails.MapPost("/send", SendAsync).ExcludeFromDescription();
        emails.MapPost(Off, SwitchOffAsync)
            .WithName("SwitchEmailOff")
            .WithSummary("Switches one kind of email off, or all, with the key from an email. Safe to repeat.")
            .WithDescription("An unknown key gets the same answer as a real one.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        emails.MapPost("/opened/{email}/{link}", CountVisitAsync)
            .WithName("CountEmailVisit")
            .WithSummary("Counts that someone came with a link in an email. It doesn't note who.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Mail programs show the address that mail services send a POST to, and some open it.
        emails.MapGet(Off, GoToPage).ExcludeFromDescription();
    }

    private static async Task<Results<Ok<RunResponse>, UnauthorizedHttpResult>> SendAsync(
        HttpRequest request,
        IConfiguration configuration,
        SendReminders send,
        TimeProvider clock,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (!request.IsFromSchedule(configuration))
        {
            return TypedResults.Unauthorized();
        }

        var sent = await send.ExecuteAsync(cancellationToken);
        LogRun(loggers.CreateLogger("Reminders"), sent, LocalTime.In("Europe/Vilnius", clock.GetUtcNow()));
        return TypedResults.Ok(new RunResponse(sent));
    }

    /// <param name="kind">"streak", "week", "away" or "all".</param>
    private static async Task<Results<Ok, NotFound>> SwitchOffAsync(
        string key, string kind, IEmailChoiceStore choices, CancellationToken cancellationToken)
    {
        if (!EmailKindName.TryRead(kind, out var kinds))
        {
            return TypedResults.NotFound();
        }

        if (Base64Url.IsValid(key))
        {
            await choices.SwitchOffAsync(Base64Url.DecodeFromChars(key), kinds, cancellationToken);
        }

        return TypedResults.Ok();
    }

    /// <param name="email">The name of its template, such as "StreakEnds".</param>
    /// <param name="link">"button" or "footer".</param>
    private static async Task<Results<NoContent, NotFound>> CountVisitAsync(string email, string link, IEmailCounter counter)
    {
        EmailEvent? what = link switch
        {
            "button" => EmailEvent.Button,
            "footer" => EmailEvent.Footer,
            _ => null,
        };
        if (what is not { } came || !counter.Knows(email))
        {
            return TypedResults.NotFound();
        }

        await counter.CountAsync(email, came);
        return TypedResults.NoContent();
    }

    /// <summary>Opening it changes nothing, because some mail programs open every link to check it.</summary>
    private static Results<RedirectHttpResult, NotFound> GoToPage(string key, string kind) =>
        EmailKindName.TryRead(kind, out _) && Base64Url.IsValid(key)
            ? TypedResults.LocalRedirect($"/emails/off/{Uri.EscapeDataString(key)}/{kind}")
            : TypedResults.NotFound();

    /// <summary>A container without time zones would send everything by UTC. The time in Vilnius shows it.</summary>
    [LoggerMessage(LogLevel.Information, "Sent {Sent} reminders. In Vilnius it's {LocalTime:yyyy-MM-dd HH:mm}")]
    private static partial void LogRun(ILogger logger, int sent, DateTimeOffset localTime);

    private sealed record RunResponse(int Sent);
}
