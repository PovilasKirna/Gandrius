using Gandrius.Application.Accounts;
using Gandrius.Application.Admin;
using Gandrius.Application.Answers;
using Gandrius.Application.Checks;
using Gandrius.Application.Course;
using Gandrius.Application.Emails;
using Gandrius.Application.Insights;
using Gandrius.Application.Progress;
using Gandrius.Application.Recordings;
using Gandrius.Application.Reminders;
using Gandrius.Application.Reports;
using Gandrius.Infrastructure.Accounts;
using Gandrius.Infrastructure.Admin;
using Gandrius.Infrastructure.Answers;
using Gandrius.Infrastructure.Checks;
using Gandrius.Infrastructure.Course;
using Gandrius.Infrastructure.Database;
using Gandrius.Infrastructure.Email;
using Gandrius.Infrastructure.Grammar;
using Gandrius.Infrastructure.Insights;
using Gandrius.Infrastructure.Progress;
using Gandrius.Infrastructure.Recordings;
using Gandrius.Infrastructure.Reminders;
using Gandrius.Infrastructure.Reports;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gandrius.Infrastructure;

public static class InfrastructureServices
{
    /// <summary>
    /// The database address is read when it's first needed, so the API can start without one. DATABASE_URL can lead
    /// through a connection pooler. DATABASE_URL_UNPOOLED, when set, leads straight to the database.
    /// </summary>
    /// <param name="direct">Go round the pooler, for commands that change the whole database.</param>
    /// <param name="keyCertificate">Encrypts the keys that protect the cookies. Empty on a developer's computer.</param>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, bool direct = false, string? keyCertificate = null)
    {
        // The container keeps no files, so these keys would be lost with it, and every guest's cookie with them.
        var keys = services.AddDataProtection().SetApplicationName("Gandrius").PersistKeysToDbContext<GandriusDbContext>();
        if (!string.IsNullOrEmpty(keyCertificate))
        {
            keys.EncryptWith(keyCertificate);
        }

        services.AddIdentityCore<Account>(options =>
            {
                AccountTables.Configure(options.Stores);
                SecondStepCheck.Configure(options.Lockout);
            })
            .AddUserStore<AccountUserStore>()
            .AddTokenProvider<AuthenticatorTokenProvider<Account>>(TokenOptions.DefaultAuthenticatorProvider);
        services.Configure<IdentityPasskeyOptions>(PasskeyStore.Configure);
        return services.AddStores(direct);
    }

    /// <param name="orToLog">Without a key, write emails to the log. Only for a developer's computer.</param>
    public static IServiceCollection AddEmails(this IServiceCollection services, bool orToLog)
    {
        services.AddHttpClient<ResendEmails>(ResendEmails.Configure);
        return services
            .AddScoped<IAccountEmails, AccountEmails>()
            .AddScoped<IRoleEmails, RoleEmails>()
            .AddScoped<IReminderEmails, ReminderEmails>()
            .AddScoped<IEmailSender>(provider =>
            {
                var resend = provider.GetRequiredService<ResendEmails>();
                IEmailSender sender =
                    resend.CanSend || !orToLog ? resend : ActivatorUtilities.CreateInstance<LoggedEmails>(provider);
                return new CountedEmails(sender, provider.GetRequiredService<IEmailCounter>());
            });
    }

    public static IServiceCollection AddRecordings(this IServiceCollection services)
    {
        services.AddHttpClient<IRecordingFiles, VercelBlob>(VercelBlob.Configure);
        services.AddHttpClient<ISpeechMaker, ElevenLabs>(ElevenLabs.Configure);
        return services.AddSingleton<ISentenceCutter, SentenceCutter>().AddSingleton<ISoundReader, SoundReader>();
    }

    private static IServiceCollection AddStores(this IServiceCollection services, bool direct) => services
        .AddDbContext<GandriusDbContext>((provider, options) =>
            GandriusDbContext.Configure(options, ConnectionFrom(provider.GetRequiredService<IConfiguration>(), direct)))
        .AddScoped(provider => new DatabaseMigrator(provider.GetRequiredService<GandriusDbContext>()))
        .AddScoped(provider => new DeploymentTurn(provider.GetRequiredService<GandriusDbContext>()))
        .AddScoped<ICourseDraftStore, CourseDraftStore>()
        .AddScoped<ICourseEditor, CourseEditor>()
        .AddScoped<ITopicEditor, TopicEditor>()
        .AddScoped<IReleaseStore, ReleaseStore>()
        .AddSingleton<ReleaseCache>()
        .AddScoped<IRecordingStore, RecordingStore>()
        .AddScoped<IRecordingChoices, RecordingChoices>()
        .AddScoped<IRecordingOrderStore, RecordingOrderStore>()
        .AddScoped<IOrderListStore, OrderListStore>()
        .AddScoped<ICheckStore, CheckStore>()
        .AddScoped<IWrongAnswers, WrongAnswers>()
        .AddScoped<IInsights, InsightViews>()
        .AddScoped<ILearnerStore, LearnerStore>()
        .AddScoped<IReportStore, ReportStore>()
        .AddScoped<IAccountStore, AccountStore>()
        .AddScoped<IMemberStore, MemberStore>()
        .AddScoped<IPeopleStore, PeopleStore>()
        .AddScoped<IKeyStore, KeyStore>()
        .AddScoped<IPanelHistory, PanelHistory>()
        .AddScoped<SecondStepCheck>()
        .AddScoped<UsedAnswers>()
        .AddScoped<ITwoStepStore, TwoStepStore>()
        .AddScoped<IPasskeyStore, PasskeyStore>()
        .AddScoped<IPasskeyHandler<Account>, PasskeyHandler<Account>>()
        .AddScoped<IGuestJoiner, GuestJoiner>()
        .AddScoped<IEmailCodeStore, EmailCodeStore>()
        .AddScoped<IReminderStore, ReminderStore>()
        .AddScoped<IEmailChoiceStore, EmailChoiceStore>()
        .AddSingleton<IEmailCounter, EmailCounter>()
        .AddHostedService<ForgetEmailCodes>()
        .AddSingleton<LithuanianDictionary>()
        .AddSingleton<ICourseGrammar, GrammarRulesAdapter>();

    private static string ConnectionFrom(IConfiguration configuration, bool direct)
    {
        var url = (direct ? configuration["DATABASE_URL_UNPOOLED"] : null) ?? configuration["DATABASE_URL"]
            ?? throw new InvalidOperationException("The environment variable DATABASE_URL isn't set.");
        return DatabaseUrl.ToConnectionString(url);
    }
}
