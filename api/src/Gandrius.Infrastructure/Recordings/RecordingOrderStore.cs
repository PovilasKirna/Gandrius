using Gandrius.Application.Recordings;
using Gandrius.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Gandrius.Infrastructure.Recordings;

internal sealed class RecordingOrderStore(GandriusDbContext database) : IRecordingOrderStore
{
    /// <summary>
    /// For orders and for lists of them. Any number will do, as long as nothing else in this database locks it.
    /// </summary>
    public const long OrderLock = 7_201_007;

    public Task<bool> AddAsync(RecordingOrder order, Guid by, DateTimeOffset at, CancellationToken cancellationToken) =>
        database.InLockedTransactionAsync(
            OrderLock,
            async cancellation =>
            {
                // The run would take a waiting line with this id for made.
                if (await database.RecordingOrders.AnyAsync(row => row.Id == order.Id, cancellation)
                    || await database.OrderListLines.AnyAsync(line => line.OrderId == order.Id, cancellation))
                {
                    return false;
                }

                database.Add(StoredOrder.From(order, by, at));
                await database.SaveChangesAsync(cancellation);
                return true;
            },
            cancellationToken);

    public Task NoteMadeAsync(
        Guid id, Recording recording, int credits, DateTimeOffset at, CancellationToken cancellationToken) =>
        database.InLockedTransactionAsync(
            OrderLock,
            async cancellation =>
            {
                // The same sound can only come out twice if someone answers in place of ElevenLabs, as in the tests.
                if (!await database.Recordings.AnyAsync(row => row.Hash == recording.Hash, cancellation))
                {
                    database.Add(StoredRecording.From(recording, at.ToUniversalTime()));
                }

                await FinishAsync(id, credits, at, order => order.Hash = recording.Hash, cancellation);
                return true;
            },
            cancellationToken);

    public Task NoteProblemAsync(
        Guid id, RecordingProblem problem, int credits, DateTimeOffset at, CancellationToken cancellationToken) =>
        database.InLockedTransactionAsync(
            OrderLock,
            async cancellation =>
            {
                await FinishAsync(id, credits, at, order => order.Problem = problem, cancellation);
                return true;
            },
            cancellationToken);

    public async Task<OrderedRecording?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await database.RecordingOrders.AsNoTracking()
            .Where(order => order.Id == id)
            .LeftJoin(
                database.Recordings,
                order => order.Hash,
                recording => recording.Hash,
                (order, recording) => new { Order = order, Recording = recording })
            .SingleOrDefaultAsync(cancellationToken);
        return row?.Order.ToOrdered(row.Recording);
    }

    public async Task<IReadOnlyList<UsedCredits>> CountCreditsAsync(
        DateTimeOffset since, CancellationToken cancellationToken)
    {
        var from = since.ToUniversalTime();
        var rows = await database.RecordingOrders
            .Where(order => order.At >= from && order.Credits > 0)
            .GroupBy(order => order.By)
            .Select(group => new { By = group.Key, Credits = group.Sum(order => order.Credits) })
            .LeftJoin(
                database.Members,
                used => used.By,
                member => member.LearnerId,
                (used, member) => new { used.By, used.Credits, Name = member == null ? null : member.Name })
            .OrderByDescending(used => used.Credits)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new UsedCredits(row.By, row.Name, row.Credits))];
    }

    private async Task FinishAsync(
        Guid id, int credits, DateTimeOffset at, Action<StoredOrder> note, CancellationToken cancellationToken)
    {
        var order = await database.RecordingOrders.SingleAsync(row => row.Id == id, cancellationToken);
        (order.Credits, order.FinishedAt) = (credits, at.ToUniversalTime());
        note(order);
        await database.SaveChangesAsync(cancellationToken);
    }
}
