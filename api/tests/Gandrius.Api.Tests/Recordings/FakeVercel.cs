using System.Collections.Concurrent;
using Gandrius.Api.Recordings;

namespace Gandrius.Api.Tests.Recordings;

/// <summary>Stands between a run and the next one, and does what Vercel does: every request that comes in gets a new token.</summary>
internal sealed class FakeVercel : DelegatingHandler
{
    public ConcurrentQueue<Call> Calls { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.TryGetValues(NextRun.TokenForVercel, out var tokens) ? tokens.Single() : null;
        Calls.Enqueue(new Call(request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), token));
        request.Headers.Add(NextRun.TokenFromVercel, $"token {Calls.Count}");
        return base.SendAsync(request, cancellationToken);
    }

    public sealed record Call(string Address, string? Authorization, string? Token);
}
