using Gandrius.Api.Hosting;
using Gandrius.Application.Recordings;

namespace Gandrius.Api.Recordings;

/// <summary>Makes the recordings of a long list while nobody waits. See docs/design/making-many-recordings.md.</summary>
internal static class RunEndpoints
{
    public static void AddRecordingRuns(this IServiceCollection services) =>
        services.AddHttpClient<NextRun>(NextRun.Configure).ConfigurePrimaryHttpMessageHandler(NextRun.NewHandler);

    public static void MapRecordingRuns(this IEndpointRouteBuilder routes) =>
        routes.MapPost("/recordings/run", RunAsync).ExcludeFromDescription();

    private static async Task<IResult> RunAsync(
        HttpContext context, IConfiguration configuration, WorkOnOrderList work, NextRun next, IHostApplicationLifetime host)
    {
        if (!context.Request.IsFromSchedule(configuration))
        {
            return TypedResults.Unauthorized();
        }

        // Whoever started this run leaves as soon as it has begun. So nothing here ends with their request.
        if (await work.TakeAsync(CancellationToken.None) is not { } turn)
        {
            return TypedResults.NoContent();
        }

        await context.Response.WriteAsync("Begun\n", CancellationToken.None);
        await context.Response.Body.FlushAsync(CancellationToken.None);
        if (await work.ExecuteAsync(turn, host.ApplicationStopping))
        {
            await next.StartAsync(context.Request);
        }

        return TypedResults.Empty;
    }
}
