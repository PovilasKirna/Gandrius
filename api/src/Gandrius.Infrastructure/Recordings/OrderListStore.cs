using Gandrius.Application.Recordings;
using Gandrius.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Gandrius.Infrastructure.Recordings;

internal sealed class OrderListStore(GandriusDbContext database) : IOrderListStore
{
    public Task<Guid?> AddAsync(OrderList list, DateTimeOffset at, CancellationToken cancellationToken) =>
        LockedAsync<Guid?>(
            async cancellation =>
            {
                var others = await database.OrderLists.Where(row => row.Id == list.Id || row.EndedAt == null)
                    .Select(row => row.Id)
                    .ToListAsync(cancellation);
                if (others.Count > 0)
                {
                    return others.Contains(list.Id) ? list.Id : others[0];
                }

                var orders = list.Orders.Select(order => order.Id).ToList();
                if (await database.OrderListLines.AnyAsync(line => orders.Contains(line.OrderId), cancellation)
                    || await database.RecordingOrders.AnyAsync(order => orders.Contains(order.Id), cancellation))
                {
                    return null;
                }

                database.Add(StoredOrderList.From(list, at));
                database.AddRange(list.Orders.Select((order, index) => StoredOrderListLine.From(list.Id, index + 1, order)));
                return list.Id;
            },
            cancellationToken);

    public Task<OrderListProgress?> FindAsync(Guid list, DateTimeOffset now, CancellationToken cancellationToken) =>
        FindFirstAsync(database.OrderLists.Where(row => row.Id == list), now, cancellationToken);

    public Task<OrderListProgress?> FindLatestAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        FindFirstAsync(database.OrderLists.OrderByDescending(row => row.At), now, cancellationToken);

    public async Task<IReadOnlyList<MadeLine>> ListMadeAsync(
        Guid list, int after, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rows = await database.OrderListLines.AsNoTracking()
            .Where(line => line.ListId == list)
            .Join(database.RecordingOrders, line => line.OrderId, order => order.Id, (line, order) => new { Line = line, Order = order })
            .Where(row => row.Line.Number > after || row.Order.FinishedAt > row.Order.At + OrderedRecording.Longest)
            .LeftJoin(
                database.Recordings,
                row => row.Order.Hash,
                recording => recording.Hash,
                (row, recording) => new { row.Line, row.Order, Recording = recording })
            .OrderBy(row => row.Line.Number)
            .ToListAsync(cancellationToken);
        return
        [
            .. rows
                .Select(row => (row.Line, Order: row.Order.ToOrdered(row.Recording).AsOf(now)))
                .TakeWhile(row => row.Order is not { Recording: null, Problem: null })
                .Select(row => new MadeLine(
                    row.Line.Number, row.Line.Text, row.Line.Voice, row.Order.Recording, row.Order.Problem)),
        ];
    }

    public Task StopAsync(Guid list, Guid by, DateTimeOffset at, CancellationToken cancellationToken) =>
        LockedAsync(
            async cancellation =>
            {
                var row = await database.OrderLists.SingleOrDefaultAsync(
                    row => row.Id == list && row.EndedAt == null, cancellation);
                if (row is null)
                {
                    return false;
                }

                if (row.StopAt is null)
                {
                    (row.StopBy, row.StopAt) = (by, at.ToUniversalTime());
                }

                if (row.IsFree(at))
                {
                    row.Finish(OrderListEnd.Stopped, at);
                }

                return true;
            },
            cancellationToken);

    public Task<OrderListTurn?> TakeAsync(
        Guid run, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken) =>
        LockedAsync(
            async cancellation =>
            {
                var row = await database.OrderLists.SingleOrDefaultAsync(row => row.EndedAt == null, cancellation);
                if (row is null || !row.IsFree(now))
                {
                    return null;
                }

                (row.Run, row.RunUntil) = (run, until.ToUniversalTime());
                return new OrderListTurn(run, row.Id, row.By);
            },
            cancellationToken);

    public async Task<OrderListRest> ReadRestAsync(Guid list, int last, CancellationToken cancellationToken)
    {
        var lines = database.OrderListLines.AsNoTracking().Where(line => line.ListId == list);
        var next = await lines
            .Where(line => !database.RecordingOrders.Any(order => order.Id == line.OrderId))
            .OrderBy(line => line.Number)
            .FirstOrDefaultAsync(cancellationToken);
        var ordered = await lines
            .Join(database.RecordingOrders, line => line.OrderId, order => order.Id, (line, order) => new { line.Number, Order = order })
            .LeftJoin(
                database.Recordings,
                row => row.Order.Hash,
                recording => recording.Hash,
                (row, recording) => new { row.Number, row.Order, Recording = recording })
            .OrderByDescending(row => row.Number)
            .Take(last)
            .ToListAsync(cancellationToken);
        return new OrderListRest(
            next?.ToOrder(),
            [.. ordered.Select(row => row.Order.ToOrdered(row.Recording))]);
    }

    public Task<TurnResult> OrderAsync(
        OrderListTurn turn,
        RecordingOrder order,
        DateTimeOffset now,
        DateTimeOffset until,
        CancellationToken cancellationToken) =>
        UnlessStoppedAsync(
            turn,
            row =>
            {
                row.RunUntil = until.ToUniversalTime();
                database.Add(StoredOrder.From(order, turn.By, now));
            },
            cancellationToken);

    public Task<TurnResult> GiveBackAsync(OrderListTurn turn, CancellationToken cancellationToken) =>
        UnlessStoppedAsync(turn, row => (row.Run, row.RunUntil) = (null, null), cancellationToken);

    public Task<OrderListEnd?> EndAsync(
        OrderListTurn turn, OrderListEnd why, DateTimeOffset at, CancellationToken cancellationToken) =>
        LockedAsync(
            async cancellation =>
            {
                if (await FindAsync(turn, cancellation) is not { } row)
                {
                    return null;
                }

                row.Finish(why is OrderListEnd.Done && row.StopAt is not null ? OrderListEnd.Stopped : why, at);
                return row.EndedBecause;
            },
            cancellationToken);

    private async Task<OrderListProgress?> FindFirstAsync(
        IQueryable<StoredOrderList> lists, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lostBefore = OrderedRecording.LostBefore(now).ToUniversalTime();
        var orders = database.OrderListLines
            .Join(database.RecordingOrders, line => line.OrderId, order => order.Id, (line, order) => new { line.ListId, Order = order });
        var row = await lists.AsNoTracking()
            .Select(list => new
            {
                List = list,
                Name = database.Members.Where(member => member.LearnerId == list.By)
                    .Select(member => member.Name)
                    .FirstOrDefault(),
                Lines = database.OrderListLines.Count(line => line.ListId == list.Id),
                Made = orders.Count(row => row.ListId == list.Id && row.Order.Hash != null),
                Failed = orders.Count(row => row.ListId == list.Id && row.Order.Hash == null
                    && (row.Order.Problem != null || row.Order.At < lostBefore)),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new OrderListProgress(
                row.List.Id,
                row.List.By,
                row.Name,
                row.List.At,
                row.Lines,
                row.Made,
                row.Failed,
                IsStopping: row.List is { StopAt: not null, EndedAt: null },
                row.List.EndedBecause);
    }

    private Task<TurnResult> UnlessStoppedAsync(
        OrderListTurn turn, Action<StoredOrderList> change, CancellationToken cancellationToken) =>
        LockedAsync(
            async cancellation =>
            {
                if (await FindAsync(turn, cancellation) is not { } row)
                {
                    return TurnResult.Lost;
                }

                if (row.StopAt is not null)
                {
                    return TurnResult.HasToStop;
                }

                change(row);
                return TurnResult.Done;
            },
            cancellationToken);

    /// <returns>Null when the run was given up for dead and another one took the list, or when the list has ended.</returns>
    private Task<StoredOrderList?> FindAsync(OrderListTurn turn, CancellationToken cancellationToken) =>
        database.OrderLists.SingleOrDefaultAsync(row => row.Id == turn.List && row.Run == turn.Run, cancellationToken);

    /// <summary>With the same lock as the orders, and saves at the end.</summary>
    private Task<T> LockedAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        database.InLockedTransactionAsync(
            RecordingOrderStore.OrderLock,
            async cancellation =>
            {
                var result = await work(cancellation);
                await database.SaveChangesAsync(cancellation);
                return result;
            },
            cancellationToken);
}
