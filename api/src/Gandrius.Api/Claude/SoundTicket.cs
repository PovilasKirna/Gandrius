using System.Security.Cryptography;
using System.Text.Json;
using Gandrius.Application.Recordings;
using Microsoft.AspNetCore.DataProtection;

namespace Gandrius.Api.Claude;

/// <summary>
/// The secret part of an address that takes one file. It says itself which one and for which text, and only this API can
/// make or read it. So nothing about an upload has to be in the database before it's there.
/// </summary>
internal sealed class SoundTicket(IDataProtectionProvider protection, TimeProvider clock)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly IDataProtector _protector = protection.CreateProtector("Gandrius.SoundTicket");

    public string Write(SentRecording sent) =>
        _protector.Protect(JsonSerializer.Serialize(new Content(sent, clock.GetUtcNow() + Lifetime)));

    /// <returns>Null when it isn't one, or when its time is over.</returns>
    public SentRecording? Read(string ticket)
    {
        try
        {
            var content = JsonSerializer.Deserialize<Content>(_protector.Unprotect(ticket));
            return content is not null && clock.GetUtcNow() < content.EndsAt ? content.Sent : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private sealed record Content(SentRecording Sent, DateTimeOffset EndsAt);
}
