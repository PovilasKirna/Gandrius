using Gandrius.Infrastructure.Database;
using Gandrius.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gandrius.Infrastructure.Tests.Database;

public sealed class MigrationTests : DatabaseTest
{
    [PostgresFact]
    public Task TheModelHasNoChangesWithoutAMigration() =>
        RunAsync<GandriusDbContext>(database =>
        {
            Assert.False(database.Database.HasPendingModelChanges());
            return Task.CompletedTask;
        });

    [PostgresFact]
    public async Task CanBeUndoneAndRepeated()
    {
        // Two people with an account, who have no guest key any more.
        await Database.ExecuteAsync(
            """
            INSERT INTO progress.learners (id, stamp, created_at, last_seen_at, revision, event_count, hearts, daily_goal,
                sound_effects, haptics)
            SELECT gen_random_uuid(), gen_random_uuid(), now(), now(), 0, 0, 5, 20, true, true FROM generate_series(1, 2)
            """);

        await RunAsync<GandriusDbContext>(database => database.Database.MigrateAsync("0"));
        Assert.Equal(0, await CountTablesAsync());

        await RunAsync<DatabaseMigrator>(migrator => migrator.MigrateAsync(default));
        await RunAsync<DatabaseMigrator>(migrator => migrator.MigrateAsync(default));
        Assert.Equal(45, await CountTablesAsync());
    }

    [PostgresFact]
    public async Task IsNotUndoneOnceAGuestHasJoined()
    {
        // Their totals have both histories in them, and nothing could take them apart again.
        await Database.ExecuteAsync(
            """
            INSERT INTO progress.learners (id, stamp, created_at, last_seen_at, revision, event_count, hearts, daily_goal,
                sound_effects, haptics)
            SELECT gen_random_uuid(), gen_random_uuid(), now(), now(), 0, 0, 5, 20, true, true FROM generate_series(1, 2);
            UPDATE progress.learners SET joined_id = (SELECT max(id::text)::uuid FROM progress.learners)
            WHERE id = (SELECT min(id::text)::uuid FROM progress.learners);
            """);

        await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync<GandriusDbContext>(database => database.Database.MigrateAsync("0")));

        Assert.Equal(1, await Database.QueryAsync<long>("SELECT count(joined_id) FROM progress.learners"));
    }

    [PostgresFact]
    public async Task CanRunSeveralTimesAtOnceOnANewDatabase()
    {
        await Database.ExecuteAsync("DROP SCHEMA course, progress, hosting, accounts, admin, insights CASCADE; DROP TABLE \"__EFMigrationsHistory\"");

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            RunAsync<DatabaseMigrator>(migrator => migrator.MigrateAsync(default))));

        Assert.Equal(45, await CountTablesAsync());
    }

    private Task<long> CountTablesAsync() =>
        Database.QueryAsync<long>(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema IN ('course', 'progress', 'hosting', 'accounts', 'admin')");
}
