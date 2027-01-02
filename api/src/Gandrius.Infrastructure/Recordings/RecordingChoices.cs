using Gandrius.Application.Checks;
using Gandrius.Application.Recordings;
using Gandrius.Infrastructure.Admin;
using Gandrius.Infrastructure.Checks;
using Gandrius.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Gandrius.Infrastructure.Recordings;

internal sealed class RecordingChoices(GandriusDbContext database) : IRecordingChoices
{
    public async Task<IReadOnlyList<KeptRecording>> ListAsync(SoundPlace place, CancellationToken cancellationToken)
    {
        var played = await database.FindPlayedAsync(place, cancellationToken);
        var rows = await database.RecordingsFor(place).AsNoTracking()
            .OrderByDescending(recording => recording.AddedAt).ThenBy(recording => recording.Hash)
            .Select(recording => new
            {
                Recording = recording,
                Reads = database.RecordingOrders.Where(order => order.Hash == recording.Hash)
                    .OrderBy(order => order.At).Select(order => order.Reads).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return
        [
            .. rows.Select(row => new KeptRecording(
                row.Recording.ToRecording(), row.Recording.AddedAt, row.Recording.Hash == played, row.Reads, row.Recording.MadeFrom)),
        ];
    }

    public async Task<ILookup<string, KeptRecording>> ListAllAsync(CancellationToken cancellationToken)
    {
        var rows = await database.Recordings.AsNoTracking()
            .OrderByDescending(row => row.AddedAt).ThenBy(row => row.Hash)
            .Select(row => new
            {
                Recording = row,
                IsSpoken = database.Spoken.Any(spoken => spoken.Text == row.Text && spoken.Hash == row.Hash),
                Reads = database.RecordingOrders.Where(order => order.Hash == row.Hash)
                    .OrderBy(order => order.At).Select(order => order.Reads).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return rows.ToLookup(
            row => row.Recording.Text,
            row => new KeptRecording(row.Recording.ToRecording(), row.Recording.AddedAt, row.IsSpoken, row.Reads, row.Recording.MadeFrom));
    }

    public async Task<ILookup<SoundPlace, KeptRecording>> ListInTalksAsync(
        IReadOnlyCollection<string> texts, CancellationToken cancellationToken)
    {
        var rows = await database.Recordings.AsNoTracking()
            .Where(row => texts.Contains(row.Text) && row.Says == null && row.Way != RecordingWay.Sentence)
            .OrderByDescending(row => row.AddedAt).ThenBy(row => row.Hash)
            .Select(row => new
            {
                Recording = row,
                // Without a choice for the voice, a talk plays what the text plays everywhere else.
                IsSpoken = database.SpokenByVoice.Any(chosen => chosen.Text == row.Text && chosen.Voice == row.Voice)
                    ? database.SpokenByVoice.Any(chosen => chosen.Hash == row.Hash)
                    : database.Spoken.Any(spoken => spoken.Hash == row.Hash),
                Reads = database.RecordingOrders.Where(order => order.Hash == row.Hash)
                    .OrderBy(order => order.At).Select(order => order.Reads).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return rows.ToLookup(
            row => new SoundPlace(row.Recording.Text, row.Recording.Voice),
            row => new KeptRecording(row.Recording.ToRecording(), row.Recording.AddedAt, row.IsSpoken, row.Reads, row.Recording.MadeFrom));
    }

    public async Task<IReadOnlyDictionary<string, NewRecordings>> FindNewAsync(CancellationToken cancellationToken)
    {
        var rows = await database.Recordings.AsNoTracking()
            .Where(recording => !database.Spoken.Any(spoken => spoken.Text == recording.Text
                && database.Recordings.Any(current => current.Hash == spoken.Hash && current.AddedAt >= recording.AddedAt)))
            .OrderByDescending(recording => recording.AddedAt).ThenBy(recording => recording.Hash)
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(recording => recording.Text)
            .ToDictionary(group => group.Key, group => new NewRecordings(group.Count(), group.First().ToRecording()));
    }

    public Task<bool> ChooseAsync(
        SoundPlace place, string hash, string lineId, Guid by, DateTimeOffset at, CancellationToken cancellationToken) =>
        database.InLockedTransactionAsync(
            RecordingStore.SpokenLock,
            async cancellation =>
            {
                if (!await database.RecordingsFor(place).AnyAsync(row => row.Hash == hash, cancellation))
                {
                    return false;
                }

                await database.LetSpeakAsync(place, hash, by, at, cancellation);

                // Always after the other one. Without it, a check that's being saved now would be missed.
                const long checkLock = CheckStore.CheckLock;
                await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({checkLock})", cancellation);
                var isChecked = await database.Checks.AnyAsync(
                    check => check.Subject == CheckSubject.Sound && check.Hash == hash
                        && !database.ChecksTakenBack.Any(undone => undone.CheckId == check.Id && undone.By == check.By),
                    cancellation);
                if (!isChecked)
                {
                    database.Add(StoredCheck.From(
                        new Check(Guid.NewGuid(), lineId, CheckSubject.Sound, hash, IsRight: true, Note: null, at), by));
                }

                await database.SaveChangesAsync(cancellation);
                return true;
            },
            cancellationToken);
}
