using System.Net;
using System.Net.Http.Json;
using Gandrius.Api.Recordings;
using Gandrius.Api.Tests.Course;
using Gandrius.Api.Tests.Recordings;
using Gandrius.Application.Admin;
using Gandrius.Application.Recordings;
using Gandrius.Tests.Support;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gandrius.Api.Tests.Admin;

public sealed class RecordingListEndpointsTests : IClassFixture<ReleasedCourse>, IAsyncLifetime, IDisposable
{
    private const string Lists = "/api/admin/recordings/lists";

    private readonly ReleasedCourse _released;
    private readonly FakeVercel _vercel = new();
    private readonly Panel? _panel;

    public RecordingListEndpointsTests(ReleasedCourse released)
    {
        _released = released;
        if (!TestDatabase.IsAvailable)
        {
            return;
        }

        _panel = new Panel(
            released,
            services => services.AddHttpClient<NextRun>().ConfigurePrimaryHttpMessageHandler(() => _vercel),
            ("CRON_SECRET", "only-vercel-knows"),
            ("VERCEL_BRANCH_URL", "test.example"));
        _vercel.InnerHandler = ((TestServer)_panel.Services.GetRequiredService<IServer>()).CreateHandler();
    }

    private FakeVoices Voices => _panel!.Voices;

    /// <summary>The tests share a database.</summary>
    public Task InitializeAsync() => TestDatabase.IsAvailable
        ? _released.Database.ExecuteAsync("DELETE FROM course.recording_list_lines; DELETE FROM course.recording_lists")
        : Task.CompletedTask;

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        _panel?.Dispose();
        _vercel.Dispose();
    }

    [PostgresFact]
    public async Task AListIsMadeWithoutThePage()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin, "Ona");
        Assert.Null(await ReadLatestAsync(ona));
        var list = NewList("Kava.", "Arbata.");

        var begun = await StartAsync(ona, list);

        Assert.Equal((list.Id, "Ona", true, 2), (begun.Id, begun.By, begun.IsMine, begun.Lines));
        var ended = await WaitForEndAsync(ona, list.Id);
        Assert.Equal(("done", 2, 0), (ended.List.End, ended.List.Made, ended.List.Failed));
        Assert.Equal(["1 kava rima", "2 arbata rima"], ended.Lines.Select(line => $"{line.Number} {line.Text} {line.Voice}"));
        Assert.Equal(Voices.Saved.Select(file => file.Hash), ended.Lines.Select(line => line.Recording!.Hash));
        Assert.Equal(ended.List, await ReadLatestAsync(ona));
        Assert.Equal(2, Assert.Single((await ReadAsync(ona, list.Id, after: 1)).Lines).Number);
    }

    [PostgresFact]
    public async Task SendingTheSameListAgainPaysOnce()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var list = NewList("Kava.");

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => StartAsync(ona, list)));
        await WaitForEndAsync(ona, list.Id);

        // Also when the answer comes much later, and the keys are gone by then.
        Voices.CanMake = false;
        Assert.Equal("done", (await StartAsync(ona, list)).End);
        Assert.Single(Voices.Read);
    }

    [PostgresFact]
    public async Task ASecondListIsRefusedAndSaysWhoBeganTheFirst()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin, "Ona");
        var jonas = await _panel.NewMemberAsync(Role.Admin, "Jonas");
        var ready = Hold();
        var first = NewList("Kava.");
        var second = NewList("Arbata.");
        await StartAsync(ona, first);

        using (var response = await SendAsync(jonas, second))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var other = (await response.Content.ReadFromJsonAsync<Progress>())!;
            Assert.Equal((first.Id, "Ona", false, null), (other.Id, other.By, other.IsMine, other.End));
        }

        ready.SetResult();
        await WaitForEndAsync(jonas, first.Id);
        Assert.Equal(["Rima: Kava."], Voices.Read);

        // Afterwards there's room for it.
        await StartAsync(jonas, second);
        await WaitForEndAsync(jonas, second.Id);
        Assert.Equal(second.Id, (await ReadLatestAsync(ona))!.Id);
    }

    [PostgresFact]
    public async Task StopFinishesTheLineInHand()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var jonas = await _panel.NewMemberAsync(Role.Admin);
        var ready = Hold();
        var list = NewList("Kava.", "Arbata.");
        await StartAsync(ona, list);
        await WaitUntilAsync(() => Voices.Read.Count == 1);

        await StopAsync(jonas, list.Id);
        await StopAsync(ona, list.Id);

        var stopping = await ReadAsync(ona, list.Id);
        Assert.Equal((true, null, 0), (stopping.List.IsStopping, stopping.List.End, stopping.List.Made));
        Assert.Empty(stopping.Lines);

        ready.SetResult();
        var ended = (await WaitForEndAsync(ona, list.Id)).List;
        Assert.Equal((false, "stopped", 1), (ended.IsStopping, ended.End, ended.Made));
        await StopAsync(ona, list.Id);
        Assert.Equal($"{jonas.Learner}", await _released.Database.QueryAsync<string>(
            $"SELECT stop_by::text FROM course.recording_lists WHERE id = '{list.Id}'"));
    }

    [PostgresFact]
    public async Task ALineSaysWhatWentWrong()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        Voices.Problem = SpeechProblem.NoCredits;
        var list = NewList("Kava.", "Arbata.");

        await StartAsync(ona, list);

        var ended = await WaitForEndAsync(ona, list.Id);
        Assert.Equal(("no-credits", 0, 1), (ended.List.End, ended.List.Made, ended.List.Failed));
        var line = Assert.Single(ended.Lines);
        Assert.Equal(("no-credits", null), (line.Problem, line.Recording));
    }

    [PostgresFact]
    public async Task ALineWhoseServerDiedCountsAsLostAfterTwoMinutes()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var list = NewList("Kava.", "Arbata.");
        await StartAsync(ona, list);
        await WaitForEndAsync(ona, list.Id);

        await ForgetAnswerAsync("1 minute");
        Assert.Equal((1, 0), await CountAsync());
        Assert.Empty((await ReadAsync(ona, list.Id)).Lines);

        await ForgetAnswerAsync("3 minutes");
        Assert.Equal((1, 1), await CountAsync());
        Assert.Equal(["no-answer", null], (await ReadAsync(ona, list.Id)).Lines.Select(line => line.Problem));

        Task ForgetAnswerAsync(string ago) => _released.Database.ExecuteAsync(
            $"""
            UPDATE course.recording_orders SET hash = NULL, finished_at = NULL, at = now() - interval '{ago}'
            WHERE id = '{list.Lines[0].Id}'
            """);

        async Task<(int Made, int Failed)> CountAsync()
        {
            var counted = (await ReadAsync(ona, list.Id)).List;
            return (counted.Made, counted.Failed);
        }
    }

    [PostgresFact]
    public async Task ASoundThatComesAfterItCountedAsLostIsStillShown()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var list = NewList("Kava.", "Arbata.");
        await StartAsync(ona, list);
        await WaitForEndAsync(ona, list.Id);
        Assert.Empty((await ReadAsync(ona, list.Id, after: 2)).Lines);

        await _released.Database.ExecuteAsync(
            $"UPDATE course.recording_orders SET finished_at = at + interval '3 minutes' WHERE id = '{list.Lines[0].Id}'");

        // The page has seen both, and the first one as lost.
        var late = Assert.Single((await ReadAsync(ona, list.Id, after: 2)).Lines);
        Assert.Equal((1, null), (late.Number, late.Problem));
        Assert.NotNull(late.Recording);
    }

    [PostgresFact]
    public async Task AListThatDoesNotFitIsRefusedAndNothingIsSaved()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var good = NewList("Kava.", "Arbata.");
        var line = good.Lines[0];

        // 200 letters are the most for one line, so this is 10,200 credits.
        var longest = $"{new string('a', RecordingOrder.MaxLength - 1)}.";
        foreach (var list in (NewRecordings[])
            [
                good with { Credits = good.Credits - 1 },
                good with { Id = Guid.Empty },
                good with { Credits = 0, Lines = [] },
                good with { Lines = [line, null!] },
                good with { Lines = [line, line], Credits = 2 * line.Reads.Length },
                good with { Lines = [line, good.Lines[1] with { Text = "pienas" }] },
                NewList([.. Enumerable.Repeat(longest, 51)]),
            ])
        {
            using var response = await SendAsync(ona, list);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Null(await ReadLatestAsync(ona));
        Assert.Empty(Voices.Read);
    }

    [PostgresFact]
    public async Task ALineCannotBeOnTwoLists()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var first = NewList("Kava.");
        await StartAsync(ona, first);
        await WaitForEndAsync(ona, first.Id);

        using var response = await SendAsync(ona, first with { Id = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single(Voices.Read);
    }

    [PostgresFact]
    public async Task ALineCannotHaveTheIdOfASingleRecording()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var list = NewList("Arbata.");
        using (var single = await MakeOneAsync(ona, list.Lines[0].Id, "Kava."))
        {
            Assert.Equal(HttpStatusCode.OK, single.StatusCode);
        }

        // Otherwise it would count as made, with the sound of the other word.
        using var response = await SendAsync(ona, list);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await ReadLatestAsync(ona));
    }

    [PostgresFact]
    public async Task ASingleRecordingCannotHaveTheIdOfALineThatIsStillWaiting()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        var ready = Hold();
        var list = NewList("Kava.", "Arbata.");
        await StartAsync(ona, list);
        await WaitUntilAsync(() => Voices.Read.Count == 1);

        using (var single = await MakeOneAsync(ona, list.Lines[1].Id, "Pienas."))
        {
            Assert.Equal(HttpStatusCode.BadRequest, single.StatusCode);
        }

        ready.SetResult();
        await WaitForEndAsync(ona, list.Id);
        Assert.Equal(["Rima: Kava.", "Rima: Arbata."], Voices.Read);
    }

    [PostgresFact]
    public async Task WithoutTheKeysNothingIsSaved()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);
        Voices.CanMake = false;

        using var response = await SendAsync(ona, NewList("Kava."));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(await ReadLatestAsync(ona));
    }

    [PostgresFact]
    public async Task AnEditorCannotSpendCredits()
    {
        var jonas = await _panel!.NewMemberAsync(Role.Editor);

        using var response = await SendAsync(jonas, NewList("Kava."));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await _released.Database.QueryAsync<long>("SELECT count(*) FROM course.recording_lists"));
    }

    [PostgresFact]
    public async Task AnUnknownListIsNotFound()
    {
        var ona = await _panel!.NewMemberAsync(Role.Admin);

        using var response = await ona.Browser.GetAsync($"{Lists}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static NewRecordings NewList(params string[] reads)
    {
        List<NewLine> lines = [.. reads.Select(read => new NewLine(Guid.NewGuid(), read, "rima", "alone", read))];
        return new NewRecordings(Guid.NewGuid(), lines.Sum(line => line.Reads.Length), lines);
    }

    /// <summary>Lets the voices wait.</summary>
    private TaskCompletionSource Hold()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Voices.Ready = ready.Task;
        return ready;
    }

    /// <summary>A single recording, without a list.</summary>
    private static Task<HttpResponseMessage> MakeOneAsync(Panel.Person person, Guid id, string text) =>
        person.Browser.PostAsJsonAsync(
            "/api/admin/recordings", new { id, text, voice = "rima", way = "alone", reads = text, credits = text.Length });

    private static Task<HttpResponseMessage> SendAsync(Panel.Person person, NewRecordings list) =>
        person.Browser.PostAsJsonAsync(Lists, list);

    private static async Task<Progress> StartAsync(Panel.Person person, NewRecordings list)
    {
        using var response = await SendAsync(person, list);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Progress>())!;
    }

    private static async Task StopAsync(Panel.Person person, Guid list)
    {
        using var response = await person.Browser.PostAsync($"{Lists}/{list}/stop", content: null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<Progress?> ReadLatestAsync(Panel.Person person)
    {
        using var response = await person.Browser.GetAsync($"{Lists}/latest");
        return response.StatusCode is HttpStatusCode.NoContent ? null : await response.Content.ReadFromJsonAsync<Progress>();
    }

    private static async Task<ProgressWithLines> ReadAsync(Panel.Person person, Guid list, int after = 0) =>
        (await person.Browser.GetFromJsonAsync<ProgressWithLines>($"{Lists}/{list}?after={after}"))!;

    private static async Task<ProgressWithLines> WaitForEndAsync(Panel.Person person, Guid list)
    {
        var read = await ReadAsync(person, list);
        await WaitUntilAsync(async () => (read = await ReadAsync(person, list)).List.End is not null);
        return read;
    }

    private static Task WaitUntilAsync(Func<bool> isDone) => WaitUntilAsync(() => Task.FromResult(isDone()));

    private static async Task WaitUntilAsync(Func<Task<bool>> isDone)
    {
        for (var tries = 0; !await isDone(); tries++)
        {
            Assert.True(tries < 200, "It never happened");
            await Task.Delay(25);
        }
    }

    private sealed record NewRecordings(Guid Id, int Credits, IReadOnlyList<NewLine> Lines);

    private sealed record NewLine(Guid Id, string Text, string Voice, string Way, string Reads);

    private sealed record Progress(
        Guid Id, string? By, bool IsMine, DateTimeOffset At, int Lines, int Made, int Failed, bool IsStopping, string? End);

    private sealed record ProgressWithLines(Progress List, IReadOnlyList<Line> Lines);

    private sealed record Line(int Number, string Text, string Voice, Sound? Recording, string? Problem);

    private sealed record Sound(string Hash);
}
