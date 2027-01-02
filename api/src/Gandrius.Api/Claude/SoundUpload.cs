using Gandrius.Application.Admin;
using Gandrius.Application.Recordings;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Gandrius.Api.Claude;

/// <summary>
/// Takes the file that Claude announced with add_sound. A tool only takes text, and Claude would have to write out 20,000
/// letters without a mistake.
/// </summary>
internal static class SoundUpload
{
    private const string Address = "/api/uploads/";

    public static string AddressOf(string ticket) => Address + ticket;

    public static void MapSoundUpload(this IEndpointRouteBuilder routes) =>
        routes.MapPut("/uploads/{ticket}", SaveAsync).ExcludeFromDescription();

    private static async Task<Results<Ok<SavedSound>, ProblemHttpResult>> SaveAsync(
        string ticket,
        HttpContext context,
        SoundTicket tickets,
        IKeyStore keys,
        AddRecording add,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        // The key can have ended since.
        if (tickets.Read(ticket) is not { } sent
            || (await keys.ListAsync(clock.GetUtcNow(), cancellationToken)).All(key => key.Id != sent.By.Key))
        {
            return Refuse(StatusCodes.Status404NotFound, "This address doesn't work, or not any more. add_sound gives a new one.");
        }

        if (await ReadAsync(context.Request.Body, cancellationToken) is not { } content)
        {
            return Refuse(StatusCodes.Status413PayloadTooLarge, $"A recording has at most {AddRecording.MaxBytes} bytes.");
        }

        try
        {
            return await add.ExecuteAsync(sent, content, cancellationToken) switch
            {
                null => TypedResults.Ok(new SavedSound(sent.Recording.Text, sent.Recording.Hash)),
                AddProblem.NoSound => Refuse(
                    StatusCodes.Status400BadRequest, "It has to be an mp3 with 44,100 samples a second, of at most 30 seconds."),
                AddProblem.OfAnotherText => Refuse(
                    StatusCodes.Status409Conflict, "Since then, this file is the recording of another text, or in another voice."),
                _ => Refuse(StatusCodes.Status400BadRequest, "The file has another SHA-256 than the one that add_sound was given."),
            };
        }
        catch (RecordingNotSavedException)
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, "The store didn't take it. Send it again in a moment.");
        }
    }

    /// <returns>Null when it's too long.</returns>
    private static async Task<ReadOnlyMemory<byte>?> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        var bytes = new byte[AddRecording.MaxBytes + 1];
        var count = await body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);
        // A plain null would turn into an empty file here.
        return count > AddRecording.MaxBytes ? (ReadOnlyMemory<byte>?)null : bytes.AsMemory(0, count);
    }

    private static ProblemHttpResult Refuse(int status, string detail) => TypedResults.Problem(detail, statusCode: status);
}

internal sealed record SavedSound(string Text, string Hash);
