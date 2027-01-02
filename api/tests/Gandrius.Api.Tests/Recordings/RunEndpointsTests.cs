using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using Gandrius.Api.Recordings;
using Gandrius.Api.Tests.Course;
using Gandrius.Application.Progress;
using Gandrius.Application.Recordings;
using Gandrius.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gandrius.Api.Tests.Recordings;

public sealed class RunEndpointsTests(ReleasedCourse released) : IClassFixture<ReleasedCourse>, IAsyncLifetime
{
    private const string Secret = "only-vercel-knows";

    private readonly FakeVoices _voices = new();
    private readonly SetClock _clock = new(DateTimeOffset.UtcNow);

    /// <summary>The tests share a database, and only one list can be unfinished in it.</summary>
    public Task InitializeAsync() => TestDatabase.IsAvailable
        ? released.Database.ExecuteAsync(
            "UPDATE course.recording_lists SET ended_at = now(), ended_because = 'Done' WHERE ended_at IS NULL")
        : Task.CompletedTask;

    public Task DisposeAsync() => Task.CompletedTask;

    [PostgresTheory]
    [InlineData(Secret, null)]
    [InlineData(Secret, "Bearer something-else")]
    [InlineData(Secret, Secret)]
    [InlineData("", "Bearer ")]
    [InlineData(null, "Bearer ")]
    public async Task NobodyElseCanStartARun(string? secret, string? authorization)
    {
        using var vercel = new Vercel();
        using var api = On(vercel, secret: secret);
        var list = await AddListAsync(api, "Kava.");

        using var response = await RunAsync(api, authorization);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_voices.Read);
        Assert.Equal("", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task WithoutAListThereIsNothingToDo()
    {
        using var vercel = new Vercel();
        using var api = On(vercel);

        using var response = await RunAsync(api, $"Bearer {Secret}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(vercel.Calls);
    }

    [PostgresFact]
    public async Task EachRunStartsTheNextWithItsOwnTokenUntilTheListIsDone()
    {
        using var vercel = new Vercel();
        using var api = On(vercel);
        vercel.InnerHandler = api.Server.CreateHandler();
        var list = await AddListAsync(api, "Kava.", "Arbata.", "Pienas.", "Duona.");
        _voices.WhileReading = PassAMinuteAsync;

        using var response = await RunAsync(api, $"Bearer {Secret}", token: "token 0");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await WaitForEndAsync(list);
        Assert.Equal(["Rima: Kava.", "Rima: Arbata.", "Rima: Pienas.", "Rima: Duona."], _voices.Read);
        Assert.Equal(["token 0", "token 1", "token 2"], vercel.Calls.Select(call => call.Token));
        Assert.All(vercel.Calls, call => Assert.Equal($"Bearer {Secret}", call.Authorization));
    }

    [PostgresTheory]
    [InlineData("production", "https://live.example/api/recordings/run")]
    [InlineData("preview", "https://test.example/api/recordings/run")]
    public async Task TheSecretOnlyGoesToTheAddressInTheSettings(string site, string expected)
    {
        using var vercel = new Vercel { InnerHandler = new Answers(HttpStatusCode.OK) };
        using var api = On(vercel, site);
        await AddListAsync(api, "Kava.", "Arbata.");
        _voices.WhileReading = PassAMinuteAsync;

        using var response = await RunAsync(api, $"Bearer {Secret}", host: "evil.example");

        // The next run begins before this one's answer ends.
        await response.Content.ReadAsStringAsync();
        var call = Assert.Single(vercel.Calls);
        Assert.Equal(expected, call.Address);
        Assert.Null(call.Token);
    }

    [PostgresFact]
    public async Task ARunThatDoesNotBeginIsTriedAgain()
    {
        using var vercel = new Vercel { InnerHandler = new Answers(null, HttpStatusCode.Found, HttpStatusCode.OK) };
        using var api = On(vercel);
        await AddListAsync(api, "Kava.", "Arbata.");
        _voices.WhileReading = PassAMinuteAsync;

        using var response = await RunAsync(api, $"Bearer {Secret}");

        await response.Content.ReadAsStringAsync();
        Assert.Equal(3, vercel.Calls.Count);
    }

    [PostgresFact]
    public async Task AfterThreeTriesTheListIsLeftToTheSchedule()
    {
        using var vercel = new Vercel { InnerHandler = new Answers(HttpStatusCode.Found) };
        using var api = On(vercel);
        var list = await AddListAsync(api, "Kava.", "Arbata.");
        _voices.WhileReading = PassAMinuteAsync;

        using (var response = await RunAsync(api, $"Bearer {Secret}"))
        {
            await response.Content.ReadAsStringAsync();
        }

        Assert.Equal(3, vercel.Calls.Count);
        Assert.Equal("", await ReadEndAsync(list));

        using var scheduled = await RunAsync(api, $"Bearer {Secret}");

        Assert.Equal(HttpStatusCode.OK, scheduled.StatusCode);
        await scheduled.Content.ReadAsStringAsync();
        Assert.Equal(["Rima: Kava.", "Rima: Arbata."], _voices.Read);
    }

    private WebApplicationFactory<Program> On(Vercel vercel, string site = "preview", string? secret = Secret) =>
        released.Api.WithWebHostBuilder(host => host
            .UseSetting("VERCEL_ENV", site)
            .UseSetting("VERCEL_PROJECT_PRODUCTION_URL", "live.example")
            .UseSetting("VERCEL_BRANCH_URL", "test.example")
            .UseSetting("CRON_SECRET", secret)
            .ConfigureTestServices(services =>
            {
                _voices.AddTo(services);
                services.AddSingleton<TimeProvider>(_clock);
                services.AddHttpClient<NextRun>().ConfigurePrimaryHttpMessageHandler(() => vercel);
            }));

    private Task PassAMinuteAsync()
    {
        _clock.Time += TimeSpan.FromMinutes(1);
        return Task.CompletedTask;
    }

    private async Task<Guid> AddListAsync(WebApplicationFactory<Program> api, params string[] reads)
    {
        await using var scope = api.Services.CreateAsyncScope();
        Assert.True(GuestKey.TryRead(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)), out var key));
        var ona = (await scope.ServiceProvider.GetRequiredService<ILearnerStore>().CreateAsync(key, _clock.Time, default))!.Id;
        await released.Database.ExecuteAsync(
            $"INSERT INTO admin.members (learner_id, name, role, since) VALUES ('{ona}', 'Ona', 'Admin', now())");
        var list = new OrderList(
            Guid.NewGuid(),
            ona,
            [.. reads.Select(read => RecordingOrder.Read(Guid.NewGuid(), read, Voice.Rima, RecordingWay.Alone, read)!)]);
        Assert.True(await scope.ServiceProvider.GetRequiredService<IOrderListStore>().AddAsync(list, _clock.Time, default));
        return list.Id;
    }

    private Task<string> ReadEndAsync(Guid list) => released.Database.QueryAsync<string>(
        $"SELECT coalesce(ended_because, '') FROM course.recording_lists WHERE id = '{list}'");

    private async Task WaitForEndAsync(Guid list)
    {
        for (var tries = 0; await ReadEndAsync(list) == ""; tries++)
        {
            Assert.True(tries < 100, "The list didn't end");
            await Task.Delay(100);
        }
    }

    private static async Task<HttpResponseMessage> RunAsync(
        WebApplicationFactory<Program> api, string? authorization, string? token = null, string? host = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/recordings/run");
        request.Headers.Host = host;
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        if (token is not null)
        {
            request.Headers.Add(NextRun.TokenFromVercel, token);
        }

        return await api.CreateClient().SendAsync(request);
    }

    private sealed record Call(string Address, string? Authorization, string? Token);

    /// <summary>Does what Vercel does: every request that comes in gets a new token.</summary>
    private sealed class Vercel : DelegatingHandler
    {
        public ConcurrentQueue<Call> Calls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = request.Headers.TryGetValues(NextRun.TokenForVercel, out var tokens) ? tokens.Single() : null;
            Calls.Enqueue(new Call(request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), token));
            request.Headers.Add(NextRun.TokenFromVercel, $"token {Calls.Count}");
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>Gives its answers one after the other, and the last one again and again. Null is no answer.</summary>
    private sealed class Answers(params HttpStatusCode?[] answers) : HttpMessageHandler
    {
        private int _asked = -1;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            answers[Math.Min(Interlocked.Increment(ref _asked), answers.Length - 1)] is { } answer
                ? Task.FromResult(new HttpResponseMessage(answer))
                : throw new HttpRequestException("The test wants it");
    }
}
