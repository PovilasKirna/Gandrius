using System.Globalization;
using Gandrius.Application.Accounts;
using Gandrius.Application.Progress;
using Gandrius.Application.Reminders;
using Gandrius.Infrastructure.Tests.Accounts;
using Gandrius.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Gandrius.Infrastructure.Tests.Reminders;

/// <summary>Runs at any time, and keeps the emails instead of sending them.</summary>
public abstract class ReminderTest : AccountTest
{
    private protected FakeReminders Emails { get; } = new();

    private protected SetClock Clock { get; } = new(Now);

    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddSingleton<TimeProvider>(Clock).AddSingleton<IReminderEmails>(Emails);
    }

    /// <param name="days">With a finished lesson, for 10 XP each.</param>
    protected async Task<RememberedLearner> AddAsync(ProvenIdentity person, EmailChoices choices, params string[] days)
    {
        var learner = await SignInAsync(person, guest: null);
        await ChooseAsync(learner, choices);
        foreach (var day in days)
        {
            await Database.ExecuteAsync($"INSERT INTO progress.daily_xp VALUES ('{learner.Id}', '{day}', 10)");
        }

        return learner;
    }

    protected Task ChooseAsync(RememberedLearner learner, EmailChoices choices) =>
        RunAsync<IEmailChoiceStore>(emails => emails.SaveAsync(learner, ChangeTo(choices), Now, default));

    internal static EmailChange ChangeTo(EmailChoices choices) =>
        new(choices.StreakReminder, choices.WeeklySummary, choices.BeenAway, choices.TimeZone);

    /// <returns>How many emails it says were sent.</returns>
    protected Task<int> RunAsync(string now)
    {
        Clock.Time = At(now);
        return RunAsync<SendReminders, int>(send => send.ExecuteAsync(default));
    }

    protected static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

    /// <summary>Gives its answers one after the other, and then says yes. Null is an error.</summary>
    private protected sealed class FakeReminders : IReminderEmails
    {
        private readonly Lock _lock = new();

        public Queue<EmailAnswer?> Answers { get; } = new();

        public List<(string Address, ReminderEmail Email)> Sent { get; } = [];

        public int Asked { get; private set; }

        public bool CanSend { get; set; } = true;

        public Action? WhileSending { get; set; }

        public Task<EmailAnswer> SendAsync(
            EmailAddress address, ReminderEmail email, byte[] offKey, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                Asked++;
                WhileSending?.Invoke();
                var answer = Answers.TryDequeue(out var next)
                    ? next ?? throw new InvalidOperationException("Something broke")
                    : new EmailAnswer(EmailOutcome.Sent);
                if (answer.Outcome is EmailOutcome.Sent)
                {
                    Sent.Add((address.Value, email));
                }

                return Task.FromResult(answer);
            }
        }
    }
}
