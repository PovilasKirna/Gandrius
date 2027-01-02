using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gandrius.Api.Tests.Accounts;
using Gandrius.Api.Tests.Course;
using Gandrius.Application.Accounts;
using Gandrius.Application.Admin;
using Gandrius.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gandrius.Api.Tests.Admin;

/// <summary>The API with people who can get into the admin panel.</summary>
internal sealed class Panel : IDisposable
{
    private readonly ReleasedCourse _released;
    private readonly WebApplicationFactory<Program> _api;
    private readonly List<IDisposable> _used = [];

    public Panel(
        ReleasedCourse released,
        Action<IServiceCollection>? replace = null,
        params (string Name, string Value)[] settings)
    {
        _released = released;
        _api = FakeGoogle.AddTo(released.Api.WithWebHostBuilder(host =>
        {
            foreach (var (name, value) in settings)
            {
                host.UseSetting(name, value);
            }

            host.ConfigureTestServices(services =>
            {
                services.AddSingleton<IAccountEmails>(new FakeEmails());
                services.AddSingleton<IRoleEmails>(Emails);
                Voices.AddTo(services);
                replace?.Invoke(services);
            });
        }));
        _used.Add(_api);
    }

    public IServiceProvider Services => _api.Services;

    public FakeVoices Voices { get; } = new();

    public FakeRoleEmails Emails { get; } = new();

    public void Dispose() => _used.ForEach(used => used.Dispose());

    public HttpClient NewBrowser() => NewBrowser(_api);

    /// <summary>Someone with an account and a passkey, who has signed in with Google only.</summary>
    public async Task<Person> NewPersonAsync(string email = "ona@example.com")
    {
        var browser = NewBrowser();
        var google = FakeGoogle.NewPerson(email);
        await FakeGoogle.SignInAsync(browser, google);
        var learner = (await browser.GetFromJsonAsync<JsonElement>("/api/account")).GetProperty("learner").GetGuid();
        var phone = new FakeDevice();
        _used.Add(phone);
        var question = await AskAsync(browser, $"/api/account/passkeys/new?learner={learner}");
        await SendAsync(browser, $"/api/account/passkeys?learner={learner}", phone.Make(question));
        return new Person(learner, browser, phone, google);
    }

    /// <summary>Someone with this role, who has just signed in with their passkey.</summary>
    public async Task<Person> NewMemberAsync(Role role, string name = "Ona", string email = "ona@example.com")
    {
        var person = await NewPersonAsync(email);
        var (exitCode, output) = await _released.Api.RunAsync("make-admin", $"{person.Learner}", name);
        Assert.True(exitCode == 0, output);
        await _released.Database.ExecuteAsync(
            $"UPDATE admin.members SET role = '{role}' WHERE learner_id = '{person.Learner}'");
        await SignInAsync(person);
        return person;
    }

    public static async Task SignInAsync(Person person) => await SendAsync(
        person.Browser,
        "/api/account/passkeys/sign-in",
        person.Phone.Answer(await AskAsync(person.Browser, "/api/account/passkeys/question")));

    /// <summary>The same people and the same cookies, but this much later.</summary>
    public async Task<HttpClient> LaterAsync(Person person, TimeSpan later)
    {
        var api = _api.WithWebHostBuilder(host => host.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new LaterClock(later))));
        _used.Add(api);
        var question = await person.Browser.PostAsync("/api/account/passkeys/question", content: null);
        var options = (await question.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("options");
        using var answered = await person.Browser.PostAsJsonAsync(
            "/api/account/passkeys/sign-in", new { credential = person.Phone.Answer(options) });
        var browser = NewBrowser(api);
        browser.DefaultRequestHeaders.Add("Cookie", answered.Headers.GetValues("Set-Cookie")
            .Single(cookie => cookie.StartsWith("__Host-learner=", StringComparison.Ordinal)).Split(';')[0]);
        return browser;
    }

    /// <summary>A key of theirs, as the page shows it once.</summary>
    public static async Task<(Guid Id, string Secret)> MakeKeyAsync(Person admin, string name = "My Claude")
    {
        using var response = await admin.Browser.PostAsJsonAsync("/api/admin/keys", new { by = admin.Learner, name });
        response.EnsureSuccessStatusCode();
        var made = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (made.GetProperty("key").GetProperty("id").GetGuid(), made.GetProperty("secret").GetString()!);
    }

    private HttpClient NewBrowser(WebApplicationFactory<Program> api)
    {
        var browser = api.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        _used.Add(browser);
        return browser;
    }

    private static async Task<JsonElement> AskAsync(HttpClient browser, string url)
    {
        using var response = await browser.PostAsync(url, content: null);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("options");
    }

    private static async Task SendAsync(HttpClient browser, string url, JsonObject credential)
    {
        using var response = await browser.PostAsJsonAsync(url, new { credential });
        var result = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetString();
        Assert.Contains(result, (string[])["added", "signed-in"]);
    }

    /// <param name="Google">What they bring back from Google, to sign in again.</param>
    public sealed record Person(Guid Learner, HttpClient Browser, FakeDevice Phone, string Google);

    private sealed class LaterClock(TimeSpan later) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + later;
    }
}
