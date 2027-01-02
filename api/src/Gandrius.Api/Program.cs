using Gandrius.Api;
using Gandrius.Api.Accounts;
using Gandrius.Api.Admin;
using Gandrius.Api.Claude;
using Gandrius.Api.Course;
using Gandrius.Api.Health;
using Gandrius.Api.Hosting;
using Gandrius.Api.Progress;
using Gandrius.Api.Recordings;
using Gandrius.Api.Reminders;
using Gandrius.Api.Reports;
using Gandrius.Application;
using Gandrius.Infrastructure;

var isCommand = CourseCommands.IsCommand(args);
var builder = WebApplication.CreateBuilder(args);
builder.AddContainerHosting();

// It reads the keys at startup already, and reports an error when there's no database, as in every build. Nothing is lost:
// a request that needs the keys tries again and fails with the same error.
builder.Logging.AddFilter("Microsoft.AspNetCore.DataProtection.KeyManagement.KeyRingProvider", LogLevel.None);
builder.Services.AddOpenApi(options => options.RequireKind().SayNullOnce());

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.ReadStrictly());
builder.Services.AddProblemDetails();

// Without this, a malformed request is an unexpected error in development, and only elsewhere a 400.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddLearnerCookie();
builder.Services.AddSingleton<PasskeyCookie>();
builder.Services.AddSingleton<SecondStepCookie>();
builder.Services.AddGoogleSignIn(builder.Configuration, builder.Environment);
builder.Services.AddSingleton<NewGuestLimit>();
builder.Services.AddSingleton<ReportLimit>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(direct: isCommand, builder.Configuration[CookieKeySettings.Certificate]);
builder.Services.AddEmails(orToLog: builder.Environment.IsDevelopment());
builder.Services.AddRecordings();
builder.Services.AddRecordingRuns();
builder.Services.AddScoped<CourseEditing>().AddScoped<ReadLine>();
builder.Services.AddClaude();

var app = builder.Build();
if (isCommand)
{
    return await CourseCommands.RunAsync(app.Services, args, Console.Out);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseOnlyThisSite();

// Answers when Google sends someone back. It reads no cookie for other requests.
app.UseAuthentication();
app.UseAdminAccess();
app.UseClaudeAccess();

var api = app.MapGroup("/api");
api.MapOpenApi("/openapi/{documentName}.json");
api.MapHealth();
api.MapCourse();
api.MapRecordings();
api.MapRecordingRuns();
api.MapProgress();
api.MapAccount();
api.MapReminders();
api.MapReports();
api.MapAdmin();
api.MapClaude();

app.Run();
return 0;
