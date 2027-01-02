using System.Net.Http.Headers;
using Gandrius.Api.Hosting;

namespace Gandrius.Api.Recordings;

/// <summary>Starts a run with a request to our own site. See docs/adr/0026-runs-that-start-each-other.md.</summary>
internal sealed partial class NextRun(HttpClient site, IConfiguration configuration, ILogger<NextRun> logger)
{
    /// <summary>Vercel adds a token to every request, which proves that what we send on comes from this project.</summary>
    public const string TokenFromVercel = "x-vercel-oidc-token";

    /// <summary>With that token in this header, a request gets past the sign-in of the test site.</summary>
    public const string TokenForVercel = "x-vercel-trusted-oidc-idp-token";

    private const int MaxAttempts = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    /// <summary>A new server needs a few seconds to start. All tries together still end before Vercel ends our own request.</summary>
    public static void Configure(HttpClient client) => client.Timeout = TimeSpan.FromSeconds(20);

    /// <summary>A redirect would lead to the sign-in, and look as if the run had begun.</summary>
    public static HttpMessageHandler NewHandler() => new SocketsHttpHandler { AllowAutoRedirect = false };

    /// <summary>Waits until the run has begun, not until it's done. If it doesn't begin, the schedule starts one later.</summary>
    /// <param name="from">The request that we're answering. Vercel's token is in it.</param>
    public async Task StartAsync(HttpRequest from)
    {
        // Never the address in the request: the secret is sent there.
        var setting = configuration["VERCEL_ENV"] == "production" ? "VERCEL_PROJECT_PRODUCTION_URL" : "VERCEL_BRANCH_URL";
        if (!Uri.TryCreate($"https://{configuration[setting]}/api/recordings/run", UriKind.Absolute, out var address))
        {
            LogNoAddress(setting);
            return;
        }

        for (var attempt = 1; !await TryAsync(address, from.Headers[TokenFromVercel].ToString()); attempt++)
        {
            if (attempt == MaxAttempts)
            {
                LogLeft();
                return;
            }

            await Task.Delay(Pause);
        }
    }

    private async Task<bool> TryAsync(Uri address, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", configuration[Schedule.Secret]);
        if (token.Length > 0)
        {
            request.Headers.TryAddWithoutValidation(TokenForVercel, token);
        }

        try
        {
            using var response = await site.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode)
            {
                LogRefused((int)response.StatusCode);
            }

            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            LogNoAnswer(error);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Error, "No run can start, because {Setting} isn't an address")]
    private partial void LogNoAddress(string setting);

    [LoggerMessage(LogLevel.Warning, "The next run didn't begin. The answer was {Status}")]
    private partial void LogRefused(int status);

    [LoggerMessage(LogLevel.Warning, "The next run didn't answer")]
    private partial void LogNoAnswer(Exception error);

    [LoggerMessage(LogLevel.Error, "The list of recordings is left to the schedule")]
    private partial void LogLeft();
}
