using System.Buffers.Text;
using System.Security.Cryptography;
using Gandrius.Application.Progress;
using Gandrius.Application.Recordings;
using Gandrius.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gandrius.Infrastructure.Tests.Recordings;

public sealed class WorkOnOrderListTests : DatabaseTest
{
    private static readonly TimeSpan UntilARunCountsAsDead = TimeSpan.FromMinutes(3);

    private readonly FakeVoices _voices = new();
    private readonly SetClock _clock = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));

    [PostgresFact]
    public async Task EachLineIsMadeInItsTurn()
    {
        var list = await AddAsync("Kava.", "Arbata.", "Pienas.");

        Assert.False(await RunAsync());

        Assert.Equal(["Rima: Kava.", "Rima: Arbata.", "Rima: Pienas."], _voices.Read);
        Assert.Equal(["made", "made", "made"], await ReadLinesAsync(list));
        Assert.Equal("Done", await ReadEndAsync(list));
        Assert.Null(await TakeAsync());
    }

    [PostgresFact]
    public async Task AfterAMinuteTheRestIsLeftToTheNextRun()
    {
        var list = await AddAsync("Kava.", "Arbata.", "Pienas.");
        _voices.WhileReading = () => PassAsync(TimeSpan.FromSeconds(40));

        Assert.True(await RunAsync());
        Assert.Equal(["made", "made", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("", await ReadEndAsync(list));

        Assert.False(await RunAsync());
        Assert.Equal(3, _voices.Read.Count);
        Assert.Equal("Done", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task OnlyOneOfSeveralRunsTakesTheList()
    {
        await AddAsync("Kava.");

        var turns = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => TakeAsync()));

        Assert.Single(turns, turn => turn is not null);
    }

    [PostgresFact]
    public async Task ARunThatWasGivenUpForDeadOrdersNothingWhenItComesBack()
    {
        var list = await AddAsync("Kava.", "Arbata.", "Pienas.", "Duona.");
        var another = false;
        _voices.WhileReading = async () =>
        {
            _voices.WhileReading = () => PassAsync(TimeSpan.FromSeconds(61));
            await PassAsync(UntilARunCountsAsDead);
            another = await RunAsync();
        };

        Assert.False(await RunAsync());

        Assert.True(another);
        Assert.Equal(["Rima: Kava.", "Rima: Arbata."], _voices.Read);

        // The sound came late, but it was paid.
        Assert.Equal(["made", "made", "waiting", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task ALostRunCannotTakeTheListFromTheOneAfterIt()
    {
        await AddAsync("Kava.");
        var lost = (await TakeAsync())!;
        await PassAsync(UntilARunCountsAsDead);
        var turn = (await TakeAsync())!;

        Assert.Equal(
            TurnResult.Lost,
            await RunAsync<IOrderListStore, TurnResult>(lists => lists.GiveBackAsync(lost, default)));
        Assert.Null(await RunAsync<IOrderListStore, OrderListEnd?>(
            lists => lists.EndAsync(lost, OrderListEnd.Done, _clock.Time, default)));

        Assert.Null(await TakeAsync());
        Assert.False(await WorkAsync(turn));
        Assert.Single(_voices.Read);
    }

    [PostgresFact]
    public async Task AServerThatDiesBeforeItOrdersLosesNothing()
    {
        var list = await AddAsync("Kava.");
        await TakeAsync();

        Assert.Null(await TakeAsync());
        await PassAsync(UntilARunCountsAsDead);

        Assert.False(await RunAsync());
        Assert.Equal(["made"], await ReadLinesAsync(list));
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALineIsNeverPaidTwiceWhenTheServerDiesInTheMiddle(bool isPaid)
    {
        var list = await AddAsync("Kava.", "Arbata.");
        if (isPaid)
        {
            _voices.WhileSaving = Die;
        }
        else
        {
            _voices.WhileReading = Die;
        }

        await Assert.ThrowsAsync<ServerDiedException>(RunAsync);
        (_voices.WhileReading, _voices.WhileSaving) = (null, null);
        Assert.Null(await TakeAsync());
        await PassAsync(UntilARunCountsAsDead);

        Assert.False(await RunAsync());

        Assert.Equal(["Rima: Kava.", "Rima: Arbata."], _voices.Read);
        Assert.Equal(["lost", "made"], await ReadLinesAsync(list));
        Assert.Equal("Done", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task AfterStopTheLineInHandIsTheLast()
    {
        var list = await AddAsync("Kava.", "Arbata.");
        _voices.WhileReading = async () =>
        {
            await StopAsync(list);
            Assert.Equal("", await ReadEndAsync(list));
            Assert.False(await TryAddAsync(NewList(list.By, "Pienas.")));
        };

        Assert.False(await RunAsync());

        Assert.Equal(["made", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("Stopped", await ReadEndAsync(list));
        Assert.True(await TryAddAsync(NewList(list.By, "Pienas.")));
    }

    [PostgresTheory]
    [InlineData(SpeechProblem.NoCredits, 1, "NoCredits")]
    [InlineData(SpeechProblem.Refused, 3, "TooManyProblems")]
    [InlineData(null, 4, "Done")]
    public async Task WhatEndsAListIsNotLeftToTheNextRun(SpeechProblem? problem, int lines, string end)
    {
        var list = await AddAsync("Kava.", "Arbata.", "Pienas.", "Duona.");
        _voices.Problem = problem;
        _voices.WhileReading = () => _voices.Read.Count == lines ? PassAsync(TimeSpan.FromSeconds(61)) : Task.CompletedTask;

        Assert.False(await RunAsync());

        Assert.Equal(lines, _voices.Read.Count);
        Assert.Equal(end, await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task AStopDuringTheLastLineOfARunLeavesNothingToTheNextOne()
    {
        var list = await AddAsync("Kava.", "Arbata.");
        _voices.WhileReading = async () =>
        {
            await StopAsync(list);
            await PassAsync(TimeSpan.FromSeconds(61));
        };

        Assert.False(await RunAsync());

        Assert.Equal(["made", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("Stopped", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task AStopDuringTheLastLineOfAllCountsToo()
    {
        var list = await AddAsync("Kava.");
        _voices.WhileReading = () => StopAsync(list);

        Assert.False(await RunAsync());

        Assert.Equal(["made"], await ReadLinesAsync(list));
        Assert.Equal("Stopped", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task WithoutARunAListStopsAtOnce()
    {
        var list = await AddAsync("Kava.");

        await StopAsync(list);
        await StopAsync(list);

        Assert.Equal("Stopped", await ReadEndAsync(list));
        Assert.Null(await TakeAsync());
        Assert.Empty(_voices.Read);
    }

    [PostgresFact]
    public async Task WithoutCreditsItStopsAtOnce()
    {
        var list = await AddAsync("Kava.", "Arbata.");
        _voices.Problem = SpeechProblem.NoCredits;

        Assert.False(await RunAsync());

        Assert.Equal(["NoCredits", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("NoCredits", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task ItStopsWhenAKeyGoesMissing()
    {
        var list = await AddAsync("Kava.", "Arbata.");
        _voices.WhileReading = () =>
        {
            _voices.CanMake = false;
            return Task.CompletedTask;
        };

        Assert.False(await RunAsync());

        Assert.Equal(["made", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("NoKey", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task ThreeProblemsInARowAreTooMany()
    {
        var list = await AddAsync("Kava.", "Arbata.", "Pienas.", "Duona.");
        _voices.WhileReading = () =>
        {
            _voices.Problem = _voices.Read.Count == 2 ? SpeechProblem.NoAnswer : SpeechProblem.Refused;
            _voices.TakesFiles = false;
            return Task.CompletedTask;
        };

        Assert.False(await RunAsync());

        Assert.Equal(["Refused", "NoAnswer", "Refused", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("TooManyProblems", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task ADeadServerCountsAsAProblemToo()
    {
        var list = await AddAsync("Kava.", "Arbata.", "Pienas.", "Duona.");
        _voices.Problem = SpeechProblem.Refused;
        _voices.WhileReading = () => _voices.Read.Count == 2 ? Die() : Task.CompletedTask;

        await Assert.ThrowsAsync<ServerDiedException>(RunAsync);
        await PassAsync(UntilARunCountsAsDead);
        Assert.False(await RunAsync());

        Assert.Equal(["Refused", "lost", "Refused", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("TooManyProblems", await ReadEndAsync(list));
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItGoesOnWhenTheServiceAnswersInBetween(bool isCut)
    {
        var list = await AddAsync("Kava.", "Arbata.", "Čia yra pienas. Pienas.", "Duona.", "Sūris.");
        _voices.HasPause = isCut;
        _voices.WhileReading = () =>
        {
            _voices.Problem = _voices.Read.Count == 3 ? null : SpeechProblem.Refused;
            return Task.CompletedTask;
        };

        Assert.False(await RunAsync());

        Assert.Equal(["Refused", "Refused", isCut ? "made" : "NotCut", "Refused", "Refused"], await ReadLinesAsync(list));
        Assert.Equal("Done", await ReadEndAsync(list));
    }

    [PostgresTheory]
    [InlineData("'Editor'")]
    [InlineData("NULL")]
    public async Task ItStopsWhenThePersonMayNoLongerMakeRecordings(string role)
    {
        var list = await AddAsync("Kava.", "Arbata.");
        _voices.WhileReading = () => Database.ExecuteAsync(
            $"UPDATE admin.members SET role = {role} WHERE learner_id = '{list.By}'");

        Assert.False(await RunAsync());

        Assert.Equal(["made", "waiting"], await ReadLinesAsync(list));
        Assert.Equal("NotAllowed", await ReadEndAsync(list));
    }

    [PostgresFact]
    public async Task AServerThatHasToStopFinishesItsLineAndLeavesTheRest()
    {
        var list = await AddAsync("Kava.", "Arbata.");
        using var stopping = new CancellationTokenSource();
        _voices.WhileReading = stopping.CancelAsync;

        Assert.True(await WorkAsync((await TakeAsync())!, stopping.Token));

        Assert.Equal(["made", "waiting"], await ReadLinesAsync(list));
        Assert.NotNull(await TakeAsync());
    }

    [PostgresFact]
    public async Task OnlyOneListCanBeMadeAtATime()
    {
        var ona = await NewAdminAsync();
        var lists = Enumerable.Range(0, 5).Select(_ => NewList(ona, "Kava.")).ToList();

        var added = await Task.WhenAll(lists.Select(TryAddAsync));

        Assert.Single(added, isAdded => isAdded);
        await RunAsync();
        Assert.True(await TryAddAsync(lists[Array.IndexOf(added, false)]));
    }

    [PostgresFact]
    public async Task TheDatabaseItselfRefusesASecondUnfinishedList()
    {
        await AddAsync("Kava.");

        await Assert.ThrowsAsync<PostgresException>(() => Database.ExecuteAsync(
            "INSERT INTO course.recording_lists (id, \"by\", at, credits) VALUES (gen_random_uuid(), gen_random_uuid(), now(), 5)"));
    }

    [PostgresFact]
    public async Task ALineKeepsEverythingThatWasOrdered()
    {
        var ona = await NewAdminAsync();
        var order = RecordingOrder.Read(
            Guid.NewGuid(), "pienas", Voice.Zilvinas, RecordingWay.Sentence, "Čia yra pienas.", "Here is milk.")!;
        await TryAddAsync(new OrderList(Guid.NewGuid(), ona, [order]));

        await RunAsync();

        var made = (await RunAsync<IRecordingOrderStore, OrderedRecording?>(orders => orders.FindAsync(order.Id, default)))!;
        Assert.Equal(order.ToRecording(made.Recording!.Hash), made.Recording);
        Assert.Equal(ona, await Database.QueryAsync<Guid>("SELECT \"by\" FROM course.recording_orders"));
    }

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.AddLogging().AddSingleton<TimeProvider>(_clock);
        _voices.AddTo(services);
    }

    private static Task Die() => throw new ServerDiedException();

    private Task PassAsync(TimeSpan time)
    {
        _clock.Time += time;
        return Task.CompletedTask;
    }

    /// <returns>Whether another run has to go on.</returns>
    private async Task<bool> RunAsync() => await WorkAsync((await TakeAsync())!);

    private Task<OrderListTurn?> TakeAsync() =>
        RunAsync<WorkOnOrderList, OrderListTurn?>(work => work.TakeAsync(default));

    private Task<bool> WorkAsync(OrderListTurn turn, CancellationToken stopping = default) =>
        RunAsync<WorkOnOrderList, bool>(work => work.ExecuteAsync(turn, stopping));

    private Task StopAsync(OrderList list) =>
        RunAsync<IOrderListStore>(lists => lists.StopAsync(list.Id, list.By, _clock.Time, default));

    private async Task<OrderList> AddAsync(params string[] reads)
    {
        var list = NewList(await NewAdminAsync(), reads);
        Assert.True(await TryAddAsync(list));
        return list;
    }

    /// <returns>Whether this list counts, and not one from before.</returns>
    private async Task<bool> TryAddAsync(OrderList list) =>
        await RunAsync<IOrderListStore, Guid?>(lists => lists.AddAsync(list, _clock.Time, default)) == list.Id;

    /// <param name="reads">The last sentence of each is the text.</param>
    private static OrderList NewList(Guid by, params string[] reads) =>
        new(Guid.NewGuid(), by, [.. reads.Select(NewOrder)]);

    private static RecordingOrder NewOrder(string reads) =>
        RecordingOrder.Read(
            Guid.NewGuid(),
            reads.Split(". ")[^1],
            Voice.Rima,
            reads.Contains(". ", StringComparison.Ordinal) ? RecordingWay.WordsBefore : RecordingWay.Alone,
            reads)!;

    private async Task<Guid> NewAdminAsync()
    {
        Assert.True(GuestKey.TryRead(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)), out var key));
        var learner = await RunAsync<ILearnerStore, RememberedLearner?>(
            learners => learners.CreateAsync(key, _clock.Time, default));
        await Database.ExecuteAsync(
            $"INSERT INTO admin.members (learner_id, name, role, since) VALUES ('{learner!.Id}', 'Ona', 'Admin', now())");
        return learner.Id;
    }

    private Task<string[]> ReadLinesAsync(OrderList list) => Database.QueryAsync<string[]>(
        $"""
        SELECT array_agg(
            CASE WHEN o.id IS NULL THEN 'waiting' WHEN o.hash IS NOT NULL THEN 'made' ELSE coalesce(o.problem, 'lost') END
            ORDER BY number)
        FROM course.recording_list_lines LEFT JOIN course.recording_orders o ON o.id = order_id
        WHERE list_id = '{list.Id}'
        """);

    /// <returns>Empty while it isn't finished.</returns>
    private Task<string> ReadEndAsync(OrderList list) => Database.QueryAsync<string>(
        $"SELECT coalesce(ended_because, '') FROM course.recording_lists WHERE id = '{list.Id}'");

    private sealed class ServerDiedException : Exception;
}
