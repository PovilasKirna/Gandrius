using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gandrius.Api.Hosting;
using Gandrius.Application.Admin;
using Gandrius.Application.Checks;
using Gandrius.Application.Course;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Gandrius.Api.Admin;

internal static class AdminEndpoints
{
    /// <summary>The admin panel. See docs/design/admin-build.md.</summary>
    public static void MapAdmin(this IEndpointRouteBuilder routes)
    {
        var admin = routes.MapGroup("/admin").WithTags("Admin")
            .ReadFromThisSiteOnly()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        admin.MapGet("/me", GetMeAsync)
            .NeedsAnyRole()
            .WithName("GetMe")
            .WithSummary("Who is asking, and what they may do.")
            .WithDescription("A 404 means that they have no role. A 403 means that they have to sign in again, with a passkey or a second step.");
        admin.MapChecks();
        admin.MapLines();
        admin.MapEdits();
        admin.MapTopics();
        admin.MapAnswers();
        admin.MapInsights();
        admin.MapReleases();
        admin.MapSounds();
        admin.MapRecordingLists();
        admin.MapPeople();
        admin.MapKeys();
        admin.MapHistory();
    }

    /// <summary>The names of roles, rights and the like, as in "check-lines".</summary>
    public static void AddAdminNames(this JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter<Role>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<Right>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<RoleOutcome>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<HistoryKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<CheckSubject>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<LineChange>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<TopicState>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<TopicProblem>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<LineEventKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<LineField>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<EditingState>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<AdminLineKind>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
    }

    private static async Task<Ok<MemberResponse>> GetMeAsync(
        HttpContext context, IMemberStore members, TimeProvider clock, CancellationToken cancellationToken)
    {
        var member = context.ReadMember();
        await members.NoteVisitAsync(member.LearnerId, clock.GetUtcNow(), cancellationToken);
        return TypedResults.Ok(MemberResponse.From(member));
    }
}

internal sealed record MemberResponse(
    Guid Learner,
    [property: Description("What the others see.")] string Name,
    Role Role,
    IReadOnlyList<Right> Rights)
{
    public static MemberResponse From(Member member) =>
        new(member.LearnerId, member.Name.Value, member.Role, Application.Admin.Rights.Of(member.Role));
}
