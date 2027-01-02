using System.Security.Cryptography;
using System.Text;

namespace Gandrius.Api.Hosting;

/// <summary>For the endpoints that only Vercel's schedule may call, and we ourselves.</summary>
internal static class Schedule
{
    /// <summary>Vercel sends it with every scheduled request.</summary>
    public const string Secret = "CRON_SECRET";

    /// <summary>Without a secret in the settings, nobody can start a run.</summary>
    public static bool IsFromSchedule(this HttpRequest request, IConfiguration configuration) =>
        configuration[Secret] is { Length: > 0 } secret
        && CryptographicOperations.FixedTimeEquals(
            Hash($"Bearer {secret}"), Hash(request.Headers.Authorization.ToString()));

    /// <summary>Hashes have one length, so the time it takes doesn't give away the length of the secret.</summary>
    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
}
