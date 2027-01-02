using Gandrius.Application.Admin;
using Microsoft.Extensions.Logging;

namespace Gandrius.Application.Recordings;

/// <summary>
/// One run: makes the lines of a list for about a minute, and leaves the rest to the next run. Nobody may be watching, so it
/// has to notice itself when it spends credits for nothing.
/// </summary>
public sealed partial class WorkOnOrderList(
    IOrderListStore lists,
    IMemberStore members,
    MakeRecording make,
    TimeProvider clock,
    ILogger<WorkOnOrderList> logger)
{
    /// <summary>The last line can take a minute and a half more, and after five minutes Vercel stops the server.</summary>
    private static readonly TimeSpan BeginsLinesFor = TimeSpan.FromMinutes(1);

    /// <summary>Longer than one line may take, so a list that's free has no line in hand.</summary>
    private static readonly TimeSpan KeepsListFor = TimeSpan.FromMinutes(3);

    private const int ProblemsInARow = 3;

    /// <returns>Null when there's nothing to do, or another run does it.</returns>
    public Task<OrderListTurn?> TakeAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return lists.TakeAsync(Guid.NewGuid(), now, now + KeepsListFor, cancellationToken);
    }

    /// <param name="stopping">The server has to stop. The line in hand is paid, so it's still finished.</param>
    /// <returns>Whether another run has to go on.</returns>
    public async Task<bool> ExecuteAsync(OrderListTurn turn, CancellationToken stopping)
    {
        var end = clock.GetUtcNow() + BeginsLinesFor;
        while (await FindNextAsync(turn) is { } next)
        {
            var now = clock.GetUtcNow();
            if (now >= end || stopping.IsCancellationRequested)
            {
                return await GoesOnAsync(turn, await lists.GiveBackAsync(turn, CancellationToken.None));
            }

            if (!await GoesOnAsync(
                turn, await lists.OrderAsync(turn, next, now, now + KeepsListFor, CancellationToken.None)))
            {
                return false;
            }

            await make.MakeAsync(next);
        }

        return false;
    }

    /// <summary>
    /// Also ends the list when there's a reason. The run asks this after its last line too, so the next one only begins when
    /// there's something to do.
    /// </summary>
    /// <returns>Null when nothing more may be made.</returns>
    private async Task<RecordingOrder?> FindNextAsync(OrderListTurn turn)
    {
        var rest = await lists.ReadRestAsync(turn.List, ProblemsInARow, CancellationToken.None);
        if (await FindEndAsync(turn, rest) is not { } end)
        {
            return rest.Next;
        }

        await EndAsync(turn, end);
        return null;
    }

    private async Task<bool> GoesOnAsync(OrderListTurn turn, TurnResult result)
    {
        switch (result)
        {
            case TurnResult.Done:
                return true;
            case TurnResult.HasToStop:
                await EndAsync(turn, OrderListEnd.Stopped);
                return false;
            default:
                LogLost(turn.List, turn.Run);
                return false;
        }
    }

    private async Task<OrderListEnd?> FindEndAsync(OrderListTurn turn, OrderListRest rest)
    {
        var now = clock.GetUtcNow();
        var problems = rest.Last.Select(order => order.AsOf(now).Problem).ToList();
        if (problems is [RecordingProblem.NoCredits, ..])
        {
            return OrderListEnd.NoCredits;
        }

        if (problems.Count == ProblemsInARow && problems.TrueForAll(WillProbablyComeAgain))
        {
            return OrderListEnd.TooManyProblems;
        }

        if (rest.Next is null)
        {
            return OrderListEnd.Done;
        }

        if (!make.IsPossible)
        {
            return OrderListEnd.NoKey;
        }

        return await members.FindAsync(turn.By, CancellationToken.None) is { } member && member.May(Right.MakeRecordings)
            ? null
            : OrderListEnd.NotAllowed;
    }

    /// <summary>A word that couldn't be cut out says nothing about the next one.</summary>
    private static bool WillProbablyComeAgain(RecordingProblem? problem) =>
        problem is RecordingProblem.Refused or RecordingProblem.NoAnswer or RecordingProblem.NotSaved;

    private async Task EndAsync(OrderListTurn turn, OrderListEnd why)
    {
        if (await lists.EndAsync(turn, why, clock.GetUtcNow(), CancellationToken.None) is { } end)
        {
            LogEnded(turn.List, end);
        }
        else
        {
            LogLost(turn.List, turn.Run);
        }
    }

    [LoggerMessage(LogLevel.Information, "The list {List} has ended: {End}")]
    private partial void LogEnded(Guid list, OrderListEnd end);

    [LoggerMessage(LogLevel.Warning, "The list {List} isn't with the run {Run} any more")]
    private partial void LogLost(Guid list, Guid run);
}
