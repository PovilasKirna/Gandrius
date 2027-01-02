using Gandrius.Application.Accounts;
using Gandrius.Application.Admin;
using Gandrius.Application.Answers;
using Gandrius.Application.Course;
using Gandrius.Application.Insights;
using Gandrius.Application.Progress;
using Gandrius.Application.Recordings;
using Gandrius.Application.Reminders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gandrius.Application;

public static class ApplicationServices
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        return services
            .AddSingleton<CourseChecker>()
            .AddScoped<CompareDraft>()
            .AddScoped<PreviewLine>()
            .AddScoped<PreviewList>()
            .AddScoped<MarkReady>()
            .AddScoped<ImportCourse>()
            .AddScoped<ReviewRelease>()
            .AddScoped<ReleaseCourse>()
            .AddScoped<ReleaseLiveAgain>()
            .AddScoped<MakeReleaseLive>()
            .AddScoped<ReviewAnswers>()
            .AddScoped<ReadInsights>()
            .AddScoped<ImportRecordings>()
            .AddScoped<MakeRecording>()
            .AddScoped<AddRecording>()
            .AddScoped<WorkOnOrderList>()
            .AddScoped<SaveEvents>()
            .AddScoped<CreateGuest>()
            .AddScoped<WelcomeNewcomer>()
            .AddScoped<SignInWithGoogle>()
            .AddScoped<SignInWithCode>()
            .AddScoped<AddWayToSignIn>()
            .AddScoped<AddPasskey>()
            .AddScoped<ChangeRole>()
            .AddScoped<FinishSignIn>()
            .AddScoped<SwitchOffTwoSteps>()
            .AddScoped<DeleteAccount>()
            .AddScoped<LiveCourse>()
            // In this order, because a run can end early. A streak can't wait until tomorrow.
            .AddScoped<IReminder, StreakReminder>()
            .AddScoped<IReminder, WeeklySummary>()
            .AddScoped<IReminder, BeenAway>()
            .AddScoped<SendReminders>();
    }
}
