using System.Net.Http.Json;
using System.Text.Json;
using Gandrius.Api.Tests.Admin;
using Gandrius.Api.Tests.Course;
using Gandrius.Application.Admin;
using Gandrius.Tests.Support;
using ModelContextProtocol.Client;

namespace Gandrius.Api.Tests.Claude;

public sealed class CourseToolsTests(ReleasedCourse released) : IClassFixture<ReleasedCourse>, IAsyncLifetime
{
    private readonly Panel? _panel = TestDatabase.IsAvailable ? new Panel(released) : null;
    private Panel.Person _ona = null!;
    private McpClient _claude = null!;

    public async Task InitializeAsync()
    {
        if (_panel is not null)
        {
            _ona = await _panel.NewMemberAsync(Role.Admin);
            _claude = await ClaudeClient.ConnectAsync(_panel.NewBrowser(), (await Panel.MakeKeyAsync(_ona)).Secret);
        }
    }

    public async Task DisposeAsync()
    {
        if (_panel is not null)
        {
            await _claude.DisposeAsync();
            _panel.Dispose();
        }
    }

    [PostgresFact]
    public async Task EachToolSaysWhetherItOnlyReads()
    {
        var tools = await _claude.ListToolsAsync();

        var byReading = tools.ToLookup(tool => tool.ProtocolTool.Annotations?.ReadOnlyHint == true, tool => tool.Name);
        Assert.Equal(
            ["get_course", "get_next_release", "get_rules", "get_sounds", "get_topic", "try_lines"],
            byReading[true].Order(StringComparer.Ordinal));
        Assert.Equal(
            ["add_lines", "add_sound", "add_topic", "change_line", "change_topic", "mark_ready", "take_out_line"],
            byReading[false].Order(StringComparer.Ordinal));
        Assert.All(tools, tool => Assert.False(string.IsNullOrWhiteSpace(tool.Description)));
    }

    [PostgresFact]
    public async Task TheCourseIsAListOfTopicsWithoutTheirLines()
    {
        var course = await _claude.UseAsync("get_course");

        Assert.Equal("until-deployment", Text(course, "editing"));
        Assert.Equal(
            """{"id":"raides","level":1,"name":"Raidės","translation":"Letters","state":"live","lessons":2,"lines":12,"notReady":0}""",
            course.GetProperty("topics")[0].GetRawText());
    }

    [PostgresFact]
    public async Task ATopicSaysWhatAPersonThoughtOfEachLine()
    {
        var topic = await _claude.UseAsync("get_topic", new { id = "kambarys" });
        Assert.Equal(("seima", "Mano kambarys", "live"), (Text(topic, "after"), Text(topic, "name"), Text(topic, "state")));
        var drill = FindLine(topic, "1d-ant-stalo");
        Assert.Equal("Knyga yra ant {stalas:gen}.", Text(drill.GetProperty("written"), "frame"));
        Assert.Equal("Knyga yra ant stalo.", Text(drill, "reads"));
        Assert.Equal(("none", null), (Text(drill, "learners"), Text(drill, "check")));

        await CheckAsync("1d-ant-stalo", isRight: true, note: null);
        await CheckAsync("1w-lova", isRight: false, note: "the bed is small");

        topic = await _claude.UseAsync("get_topic", new { id = "kambarys" });
        Assert.Equal("right", Text(FindLine(topic, "1d-ant-stalo"), "check"));
        Assert.Equal(("wrong", "the bed is small"), (Text(FindLine(topic, "1w-lova"), "check"), Text(FindLine(topic, "1w-lova"), "note")));
        Assert.Null(Text(FindLine(topic, "1w-stalas"), "check"));
    }

    [PostgresFact]
    public async Task ANewTopicWaitsAndTheNextReleaseSaysSo()
    {
        using var made = await _ona.Browser.PostAsJsonAsync(
            "/api/admin/topics",
            new { name = "Mano spalvos", translation = "My colours", grammar = "", level = 1, after = "raides", lessons = 2 });
        using var added = await _ona.Browser.PostAsJsonAsync("/api/admin/topics/mano-spalvos/lines", new
        {
            lines = new[] { Word("raudona", "red"), Word("geltona", "yellow") },
        });
        added.EnsureSuccessStatusCode();

        var summary = (await _claude.UseAsync("get_course")).GetProperty("topics")[1];
        Assert.Equal(("mano-spalvos", "waiting"), (Text(summary, "id"), Text(summary, "state")));
        Assert.Equal(2, summary.GetProperty("notReady").GetInt32());

        var release = await _claude.UseAsync("get_next_release");
        Assert.True(release.GetProperty("isSame").GetBoolean());
        Assert.Equal(
            """{"id":"mano-spalvos","name":"Mano spalvos","state":"waiting","new":0,"changed":0,"takenOut":0,"waiting":2}""",
            // Other tests may have left topics of their own.
            release.GetProperty("topics").EnumerateArray().Single(each => Text(each, "id") == "mano-spalvos").GetRawText());

        var topic = await _claude.UseAsync("get_topic", new { id = "mano-spalvos" });
        Assert.Equal(0, topic.GetProperty("problems").GetArrayLength());
        var tried = await _claude.UseAsync("try_lines", new { topicId = "mano-spalvos", lines = new[] { Word("geltona", "yellow"), Word("suo", "dog") } });
        Assert.Equal(
            """{"new":1,"alreadyThere":[1],"problems":[{"line":2,"text":"suo","problem":"not in the dictionary: suo","suggestions":["šuo"]}]}""",
            tried.GetRawText());
    }

    [PostgresFact]
    public async Task ALineThatNoLessonHasIsNotLeftOut()
    {
        using var made = await _ona.Browser.PostAsJsonAsync(
            "/api/admin/topics",
            new { name = "Mano knygos", translation = "My books", grammar = "", level = 1, after = "raides", lessons = 1 });
        using var added = await _ona.Browser.PostAsJsonAsync(
            "/api/admin/topics/mano-knygos/lines", new { lines = new[] { Word("knyga", "book"), Word("puslapis", "page") } });
        added.EnsureSuccessStatusCode();
        var lines = (await _claude.UseAsync("get_topic", new { id = "mano-knygos" })).GetProperty("lessons")[0].GetProperty("lines");
        await released.Database.ExecuteAsync(
            $"""UPDATE course.topics SET lessons = '[["{Text(lines[0], "id")}"]]' WHERE id = 'mano-knygos'""");

        var topic = await _claude.UseAsync("get_topic", new { id = "mano-knygos" });

        Assert.Equal(Text(lines[1], "id"), Text(Assert.Single(topic.GetProperty("unplaced").EnumerateArray()), "id"));
    }

    [PostgresFact]
    public async Task ADrillWithItsOwnChoicesCanBeTried()
    {
        var drill = new
        {
            kind = "drill",
            lt = "Knyga yra ant stal[o].",
            en = "The book is on the table.",
            options = new[] { new { text = "o", name = "genitive" }, new { text = "as", name = "nominative" } },
            tip = "ant takes the genitive",
        };

        var tried = await _claude.UseAsync("try_lines", new { topicId = "kambarys", lines = new[] { In(1, drill) } });

        Assert.Equal("""{"new":1,"alreadyThere":[],"problems":[]}""", tried.GetRawText());
    }

    [PostgresFact]
    public async Task ATalkCanBeTriedInPractice()
    {
        var talk = new { lesson = 2, isPractice = true, line = TalkEndpointsTests.TalkOf("At home") };

        var tried = await _claude.UseAsync("try_lines", new { topicId = "maistas", lines = new[] { talk } });

        Assert.Equal("""{"new":1,"alreadyThere":[],"problems":[]}""", tried.GetRawText());
    }

    [PostgresFact]
    public async Task AListThatCannotBeReadSaysWhichLineItIs()
    {
        var good = Word("stalas", "table");

        Assert.Contains("line 2 can't be read", await TryAsync(good, Word(" ", "table")), StringComparison.Ordinal);
        Assert.Contains("Line 2 can't be read", await TryAsync(good, In(1, new { lt = "stalas", en = "table" })), StringComparison.Ordinal);
        Assert.Contains("Line 3 can't be read", await TryAsync(good, good, In(1, new { kind = "poem", lt = "stalas", en = "table" })), StringComparison.Ordinal);
        Assert.Contains("Line 1 can't be read", await TryAsync(In(1, new { kind = "phrase", lt = "Čia stalas.", en = "Here's a table." })), StringComparison.Ordinal);
        Assert.Contains("line 1 is in the wrong place", await TryAsync(new { lesson = 1, isPractice = true, line = new { kind = "word", lt = "stalas", en = "table" } }), StringComparison.Ordinal);
        Assert.Contains("line 1 is in the wrong place", await TryAsync(In(1, TalkEndpointsTests.TalkOf("At home"))), StringComparison.Ordinal);
        Assert.Contains("at most 200", await TryAsync([.. Enumerable.Repeat(good, 201)]), StringComparison.Ordinal);
        Assert.Contains("doesn't have all these lessons", await TryAsync(In(3, new { kind = "word", lt = "stalas", en = "table" })), StringComparison.Ordinal);
        Assert.Contains("get_course has the ids", await _claude.FailAsync("get_topic", new { id = "nowhere" }), StringComparison.Ordinal);

        Task<string> TryAsync(params object[] lines) => _claude.FailAsync("try_lines", new { topicId = "kambarys", lines });
    }

    [PostgresFact]
    public async Task TheRulesHaveTheNamesThatAFrameUses() =>
        Assert.Contains((await _claude.UseAsync("get_rules")).EnumerateArray(), rule => Text(rule, "name") == "ant");

    private async Task CheckAsync(string lineId, bool isRight, string? note)
    {
        var lines = await _ona.Browser.GetFromJsonAsync<JsonElement>("/api/admin/lines");
        var hash = Text(lines.GetProperty("lines").EnumerateArray().Single(line => Text(line, "id") == lineId), "textHash");
        using var saved = await _ona.Browser.PostAsJsonAsync("/api/admin/checks", new
        {
            by = _ona.Learner,
            checks = new[] { new { id = Guid.NewGuid(), lineId, subject = "text", hash, isRight, note, at = DateTimeOffset.UtcNow } },
            takenBack = Array.Empty<Guid>(),
        });
        saved.EnsureSuccessStatusCode();
    }

    private static JsonElement FindLine(JsonElement topic, string id) =>
        topic.GetProperty("lessons").EnumerateArray()
            .SelectMany(lesson => lesson.GetProperty("lines").EnumerateArray())
            .Single(line => Text(line, "id") == id);

    private static object Word(string lt, string en) => In(1, new { kind = "word", lt, en });

    private static object In(int lesson, object line) => new { lesson, isPractice = false, line };

    private static string? Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) ? value.GetString() : null;
}
