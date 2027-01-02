using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Gandrius.Api.Tests.Admin;
using Gandrius.Api.Tests.Course;
using Gandrius.Application.Admin;
using Gandrius.Tests.Support;
using ModelContextProtocol.Client;

namespace Gandrius.Api.Tests.Claude;

/// <summary>Each test has a word of its own, because they share a database.</summary>
public sealed class AddSoundToolTests(ReleasedCourse released) : IClassFixture<ReleasedCourse>, IAsyncLifetime
{
    private const string MadeFrom = "The first half of one recording, the rest from another";

    private readonly Panel? _panel = TestDatabase.IsAvailable ? new Panel(released) : null;
    private Panel.Person _ona = null!;
    private Guid _key;
    private McpClient _claude = null!;

    public async Task InitializeAsync()
    {
        if (_panel is not null)
        {
            _ona = await _panel.NewMemberAsync(Role.Admin, "Austėja");
            (_key, var secret) = await Panel.MakeKeyAsync(_ona);
            _claude = await ClaudeClient.ConnectAsync(_panel.NewBrowser(), secret);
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
    public async Task AFileWaitsUntilAPersonChoosesIt()
    {
        var sound = NewMp3();
        var address = await AskAsync("lova", sound);
        Assert.Empty(await ListAsync("lova"));

        Assert.Equal((HttpStatusCode.OK, ""), await SendAsync(address, sound));

        var added = Assert.Single(await ListAsync("lova"));
        Assert.Equal(
            (HashOf(sound), "rima", "alone", MadeFrom, false),
            (Text(added.GetProperty("recording"), "hash"), Text(added.GetProperty("recording"), "voice"),
                Text(added.GetProperty("recording"), "way"), Text(added, "madeFrom"), added.GetProperty("isSpoken").GetBoolean()));
        Assert.Equal(sound, Assert.Single(_panel!.Voices.Saved).Content.ToArray());
        Assert.Empty(_panel.Voices.Read);
        Assert.DoesNotContain(HashOf(sound), await ReadPlayedAsync(), StringComparison.Ordinal);

        var sounds = await _claude.UseAsync("get_sounds", new { show = "not-checked", topicId = "kambarys" });
        var seen = sounds.GetProperty("texts").EnumerateArray().Single(each => Text(each, "lt") == "lova").GetProperty("recordings")[0];
        Assert.Equal((HashOf(sound), MadeFrom), (Text(seen, "hash"), Text(seen, "madeFrom")));

        using var chosen = await _ona.Browser.PutAsJsonAsync(
            "/api/admin/spoken", new { lineId = "1w-lova", text = "lova", hash = HashOf(sound) });
        chosen.EnsureSuccessStatusCode();
        Assert.Contains(HashOf(sound), await ReadPlayedAsync(), StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task TheHistorySaysThatClaudeAddedIt()
    {
        var sound = NewMp3();
        await SendAsync(await AskAsync("stalas", sound), sound);

        var history = await _ona.Browser.GetFromJsonAsync<JsonElement>("/api/admin/history?part=course&words=stalas");

        var entry = Assert.Single(history.GetProperty("entries").EnumerateArray(), each => Text(each, "kind") == "recording-added");
        Assert.Equal(("Austėja", true, "stalas"), (Text(entry, "by"), entry.GetProperty("isWithClaude").GetBoolean(), Text(entry, "about")));
        Assert.Equal(HashOf(sound), Text(entry.GetProperty("recordingAfter"), "hash"));
    }

    [PostgresFact]
    public async Task SendingItTwiceAddsItOnce()
    {
        var sound = NewMp3();
        var address = await AskAsync("langas", sound);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(address, sound)).Status);

        // It's there, so the store isn't asked again.
        _panel!.Voices.TakesFiles = false;
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(address, sound)).Status);

        Assert.Single(await ListAsync("langas"));
        var again = await AskForAsync("Langas.", HashOf(sound));
        Assert.True(again.GetProperty("isThere").GetBoolean());
        Assert.False(again.TryGetProperty("address", out _));
        Assert.Contains("\"langas\" by Rima", await FailAsync("lova", sound: sound), StringComparison.Ordinal);
    }

    /// <summary>Sending it again would never help, so it isn't the answer of a store that refuses.</summary>
    [PostgresFact]
    public async Task AFileOfTwoTextsIsOnlyAddedToTheFirst()
    {
        var sound = NewMp3();
        var first = await AskAsync("Kur mano knyga?", sound);
        var second = await AskAsync("Čia mano kambarys.", sound);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(first, sound)).Status);

        await RefusesAsync(HttpStatusCode.Conflict, "is the recording of another text", second, sound);

        Assert.Single(_panel!.Voices.Saved);
        Assert.Empty(await ListAsync("Čia mano kambarys."));
    }

    [PostgresFact]
    public async Task AnAddressTakesOnlyTheFileItIsFor()
    {
        var sound = NewMp3();
        var address = await AskAsync("kėdė", sound);

        await RefusesAsync(HttpStatusCode.BadRequest, "another SHA-256", address, NewMp3());
        await RefusesAsync(HttpStatusCode.BadRequest, "has to be an mp3", address, []);
        await RefusesAsync(HttpStatusCode.BadRequest, "has to be an mp3", address, "<script>"u8.ToArray());
        await RefusesAsync(HttpStatusCode.BadRequest, "has to be an mp3", address, [.. sound, .. "<script>"u8]);
        await RefusesAsync(HttpStatusCode.BadRequest, "has to be an mp3", address, NewMp3(frames: 1160));
        await RefusesAsync(HttpStatusCode.RequestEntityTooLarge, "at most 500000 bytes", address, new byte[500_001]);
        await RefusesAsync(HttpStatusCode.NotFound, "add_sound gives a new one", $"{address}A", sound);
        await RefusesAsync(HttpStatusCode.NotFound, "add_sound gives a new one", "/api/uploads/anything", sound);

        Assert.Empty(_panel!.Voices.Saved);
        Assert.Empty(await ListAsync("kėdė"));
    }

    [PostgresFact]
    public async Task AnAddressEndsAfterTenMinutesAndWithItsKey()
    {
        var sound = NewMp3();
        var address = await AskAsync("kambarys", sound);

        var later = await _panel!.LaterAsync(_ona, TimeSpan.FromMinutes(11));
        using var late = await later.PutAsync(address, new ByteArrayContent(sound));
        Assert.Equal(HttpStatusCode.NotFound, late.StatusCode);

        using var ended = await _ona.Browser.DeleteAsync($"/api/admin/keys/{_key}");
        ended.EnsureSuccessStatusCode();
        await RefusesAsync(HttpStatusCode.NotFound, "add_sound gives a new one", address, sound);
        Assert.Empty(_panel.Voices.Saved);
    }

    [PostgresFact]
    public async Task WhenTheStoreRefusesNothingIsAdded()
    {
        var sound = NewMp3();
        var address = await AskAsync("spinta", sound);
        _panel!.Voices.TakesFiles = false;
        await RefusesAsync(HttpStatusCode.ServiceUnavailable, "Send it again", address, sound);
        Assert.Empty(await ListAsync("spinta"));

        _panel.Voices.TakesFiles = true;
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(address, sound)).Status);
    }

    [PostgresFact]
    public async Task WhatDoesNotFitGetsNoAddress()
    {
        Assert.Contains("No line of the course", await FailAsync("Šito kurse nėra."), StringComparison.Ordinal);
        Assert.Contains("64 small hexadecimal digits", await FailAsync("lova", sha256: new string('A', 64)), StringComparison.Ordinal);
        Assert.Contains("at most 200 letters", await FailAsync("lova", madeFrom: " "), StringComparison.Ordinal);
        Assert.Contains("at most 200 letters", await FailAsync("lova", madeFrom: new string('a', 201)), StringComparison.Ordinal);
        Assert.Contains("at most 200 letters", await FailAsync("lova", madeFrom: "two\nlines"), StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ALineOfATalkOnlyGetsItsOwnVoice()
    {
        const string Line = "Ar mėgsti sūrį?";
        using var added = await _ona.Browser.PostAsJsonAsync("/api/admin/topics/maistas/lines", new
        {
            lines = new[] { new { lesson = 1, isPractice = true, line = TalkEndpointsTests.TalkOf("At the market", Line) } },
        });
        added.EnsureSuccessStatusCode();

        Assert.Contains("in this voice", await FailAsync(Line, voice: "zilvinas"), StringComparison.Ordinal);
        Assert.NotNull(await AskAsync(Line, NewMp3()));
    }

    /// <summary>Frames of silence, with something in them that makes each file another one.</summary>
    private static byte[] NewMp3(int frames = 40)
    {
        const int FrameLength = 417;
        var mp3 = new byte[frames * FrameLength];
        for (var at = 0; at < mp3.Length; at += FrameLength)
        {
            ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0x00]).CopyTo(mp3.AsSpan(at));
        }

        RandomNumberGenerator.Fill(mp3.AsSpan(^16));
        return mp3;
    }

    private static string HashOf(byte[] sound) => Convert.ToHexStringLower(SHA256.HashData(sound));

    private Task<JsonElement> AskForAsync(string text, string sha256) =>
        _claude.UseAsync("add_sound", new { text, voice = "rima", sha256, madeFrom = MadeFrom });

    private async Task<string> AskAsync(string text, byte[] sound)
    {
        var answer = await AskForAsync(text, HashOf(sound));
        Assert.False(answer.GetProperty("isThere").GetBoolean());
        return Text(answer, "address")!;
    }

    private Task<string> FailAsync(
        string text, string voice = "rima", string? sha256 = null, string madeFrom = MadeFrom, byte[]? sound = null) =>
        _claude.FailAsync("add_sound", new { text, voice, sha256 = sha256 ?? HashOf(sound ?? NewMp3()), madeFrom });

    /// <summary>As curl does it, without a key and without a cookie.</summary>
    private async Task<(HttpStatusCode Status, string Problem)> SendAsync(string address, byte[] sound)
    {
        using var browser = _panel!.NewBrowser();
        using var response = await browser.PutAsync(address, new ByteArrayContent(sound));
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (response.StatusCode, Text(answer, "detail") ?? "");
    }

    private async Task RefusesAsync(HttpStatusCode status, string problem, string address, byte[] sound)
    {
        var (answered, said) = await SendAsync(address, sound);
        Assert.Equal(status, answered);
        Assert.Contains(problem, said, StringComparison.Ordinal);
    }

    private async Task<IReadOnlyList<JsonElement>> ListAsync(string text) =>
        [.. (await _ona.Browser.GetFromJsonAsync<JsonElement>($"/api/admin/recordings?text={Uri.EscapeDataString(text)}")).EnumerateArray()];

    private async Task<string> ReadPlayedAsync() => await _ona.Browser.GetStringAsync("/api/recordings");

    private static string? Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) ? value.GetString() : null;
}
