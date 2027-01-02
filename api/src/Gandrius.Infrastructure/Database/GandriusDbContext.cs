using System.Buffers.Binary;
using System.Data;
using Gandrius.Application.Progress;
using Gandrius.Domain.Course;
using Gandrius.Infrastructure.Accounts;
using Gandrius.Infrastructure.Admin;
using Gandrius.Infrastructure.Answers;
using Gandrius.Infrastructure.Checks;
using Gandrius.Infrastructure.Course;
using Gandrius.Infrastructure.Email;
using Gandrius.Infrastructure.Progress;
using Gandrius.Infrastructure.Recordings;
using Gandrius.Infrastructure.Reminders;
using Gandrius.Infrastructure.Reports;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Gandrius.Infrastructure.Database;

internal sealed class GandriusDbContext(DbContextOptions<GandriusDbContext> options)
    : IdentityUserContext<Account, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Level> Levels => Set<Level>();

    public DbSet<Topic> Topics => Set<Topic>();

    public DbSet<Line> Lines => Set<Line>();

    public DbSet<DraftLexicon> Lexicons => Set<DraftLexicon>();

    public DbSet<Release> Releases => Set<Release>();

    public DbSet<ReleaseActivation> Activations => Set<ReleaseActivation>();

    public DbSet<StoredReleaseSource> ReleaseSources => Set<StoredReleaseSource>();

    public DbSet<StoredLineChange> LineChanges => Set<StoredLineChange>();

    public DbSet<StoredSource> CourseSources => Set<StoredSource>();

    public DbSet<StoredRecording> Recordings => Set<StoredRecording>();

    public DbSet<SpokenRow> Spoken => Set<SpokenRow>();

    public DbSet<SpokenByVoiceRow> SpokenByVoice => Set<SpokenByVoiceRow>();

    public DbSet<StoredOrder> RecordingOrders => Set<StoredOrder>();

    public DbSet<StoredOrderList> OrderLists => Set<StoredOrderList>();

    public DbSet<StoredOrderListLine> OrderListLines => Set<StoredOrderListLine>();

    public DbSet<StoredCheck> Checks => Set<StoredCheck>();

    public DbSet<TakenBackCheck> ChecksTakenBack => Set<TakenBackCheck>();

    public DbSet<StoredAnswerDecision> AnswerDecisions => Set<StoredAnswerDecision>();

    public DbSet<Learner> Learners => Set<Learner>();

    public DbSet<StoredAnswer> Answers => Set<StoredAnswer>();

    public DbSet<StoredPlacementAnswer> PlacementAnswers => Set<StoredPlacementAnswer>();

    public DbSet<StoredLesson> FinishedLessons => Set<StoredLesson>();

    public DbSet<StoredKnownChange> KnownChanges => Set<StoredKnownChange>();

    public DbSet<StoredSettings> SettingsChanges => Set<StoredSettings>();

    public DbSet<StoredImport> Imports => Set<StoredImport>();

    public DbSet<StoredMemory> Memories => Set<StoredMemory>();

    public DbSet<LessonDone> LessonsDone => Set<LessonDone>();

    public DbSet<StepParts> StepParts => Set<StepParts>();

    public DbSet<DailyXp> DailyXp => Set<DailyXp>();

    public DbSet<StoredReport> Reports => Set<StoredReport>();

    public DbSet<EndedGuestKey> EndedGuestKeys => Set<EndedGuestKey>();

    public DbSet<EmailCode> EmailCodes => Set<EmailCode>();

    public DbSet<UsedAnswer> UsedAnswers => Set<UsedAnswer>();

    public DbSet<StoredEmailChoices> EmailChoices => Set<StoredEmailChoices>();

    public DbSet<SentEmail> SentEmails => Set<SentEmail>();

    public DbSet<EmailCount> EmailCounts => Set<EmailCount>();

    public DbSet<StoredMember> Members => Set<StoredMember>();

    public DbSet<StoredChange> Changes => Set<StoredChange>();

    public DbSet<StoredKey> Keys => Set<StoredKey>();

    /// <summary>Protect the guests' cookies. ASP.NET Core makes a new one every 90 days.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public static void Configure(DbContextOptionsBuilder options, string? connection) =>
        options
            .UseNpgsql(connection, postgres => postgres.EnableRetryOnFailure(3, TimeSpan.FromSeconds(3), null))
            .UseSnakeCaseNamingConvention()

            // Otherwise every query is in the log, which hides everything else.
            .ConfigureWarnings(events => events.Log((RelationalEventId.CommandExecuted, LogLevel.Debug)));

    /// <summary>
    /// Runs the work in one transaction, and again from the start when the connection drops. When it dropped after
    /// everything was saved, the work isn't done twice. Inside another transaction, the work is part of that.
    /// </summary>
    public Task<T> InTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken,
        IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        if (Database.CurrentTransaction is not null)
        {
            return work(cancellationToken);
        }

        var (transactionId, result) = ("", default(T)!);
        return Database.CreateExecutionStrategy().ExecuteAsync(
            async cancellation =>
            {
                if (transactionId.Length > 0 && await IsCommittedAsync(transactionId, cancellation))
                {
                    return result;
                }

                ChangeTracker.Clear();
                await using var transaction = await Database.BeginTransactionAsync(isolation, cancellation);
                result = await work(cancellation);

                // Empty when nothing was written. Then doing it again does no harm.
                transactionId = await Database
                    .SqlQuery<string>($"SELECT coalesce(pg_current_xact_id_if_assigned()::text, '') AS \"Value\"")
                    .SingleAsync(cancellation);
                await transaction.CommitAsync(cancellation);
                return result;
            },
            cancellationToken);
    }

    /// <summary>What became of a transaction whose answer got lost.</summary>
    private async Task<bool> IsCommittedAsync(string transactionId, CancellationToken cancellationToken)
    {
        for (var tries = 0; tries < 100; tries++)
        {
            var status = await Database
                .SqlQuery<string>($"SELECT coalesce(pg_xact_status({transactionId}::xid8), '') AS \"Value\"")
                .SingleAsync(cancellationToken);
            if (status != "in progress")
            {
                return status == "committed";
            }

            // The server hasn't noticed yet that the connection is gone, or is still saving.
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }

        throw new TimeoutException("A transaction didn't end after its connection was lost.");
    }

    /// <summary>
    /// A transaction during which no other work with the same lock runs. The lock ends with the transaction, so it also
    /// holds behind a connection pooler.
    /// </summary>
    public Task<T> InLockedTransactionAsync<T>(
        long lockKey, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        InTransactionAsync(
            async cancellation =>
            {
                await LockAsync(lockKey, cancellation);
                return await work(cancellation);
            },
            cancellationToken);

    /// <summary>For a transaction that needs one more lock. Everyone has to take them in the order of their numbers.</summary>
    public Task LockAsync(long lockKey, CancellationToken cancellationToken) =>
        Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey})", cancellationToken);

    /// <summary>The ids of everything the learner did. Each counts once, also when it comes back as another kind.</summary>
    public IQueryable<Guid> EventIdsOf(Guid learnerId) =>
        Answers.Where(row => row.LearnerId == learnerId).Select(row => row.EventId)
            .Concat(PlacementAnswers.Where(row => row.LearnerId == learnerId).Select(row => row.EventId))
            .Concat(FinishedLessons.Where(row => row.LearnerId == learnerId).Select(row => row.EventId))
            .Concat(KnownChanges.Where(row => row.LearnerId == learnerId).Select(row => row.EventId))
            .Concat(SettingsChanges.Where(row => row.LearnerId == learnerId).Select(row => row.EventId));

    /// <summary>Whether they may do something in the admin panel.</summary>
    public Task<bool> HasRoleAsync(Guid learnerId, CancellationToken cancellationToken) =>
        Members.AnyAsync(member => member.LearnerId == learnerId && member.Role != null, cancellationToken);

    /// <summary>
    /// Whoever changes something about a learner waits here for the one before, until the end of the transaction.
    /// </summary>
    public Task<Learner?> LockLearnerAsync(Guid id, CancellationToken cancellationToken) =>
        Learners
            .FromSql($"SELECT * FROM progress.learners WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Whoever adds a guest or ends their key waits here for others with the same key, until the end of the transaction.
    /// </summary>
    public Task LockGuestKeyAsync(GuestKey key, CancellationToken cancellationToken)
    {
        var lockKey = BinaryPrimitives.ReadInt64BigEndian(key.Hash);
        return Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey})", cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(GandriusDbContext).Assembly);
        modelBuilder.Entity<DataProtectionKey>().ToTable("data_protection_keys", "hosting");
    }
}
