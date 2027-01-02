using Gandrius.Application.Recordings;
using Gandrius.Infrastructure.Admin;
using Gandrius.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Gandrius.Infrastructure.Recordings;

internal sealed class RecordingStore(GandriusDbContext database) : IRecordingStore
{
    /// <summary>Any number will do, as long as nothing else in this database locks it.</summary>
    public const long SpokenLock = 7_201_005;

    public async Task<IReadOnlyList<Recording>> ListSpokenAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from spoken in database.Spoken
            join recording in database.Recordings on spoken.Hash equals recording.Hash
            orderby spoken.Text
            select recording).AsNoTracking().ToListAsync(cancellationToken);
        return [.. rows.Select(row => row.ToRecording())];
    }

    public async Task<IReadOnlyList<Recording>> ListSpokenByVoiceAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from spoken in database.SpokenByVoice
            join recording in database.Recordings on spoken.Hash equals recording.Hash
            orderby spoken.Text, spoken.Voice
            select recording).AsNoTracking().ToListAsync(cancellationToken);
        return [.. rows.Select(row => row.ToRecording())];
    }

    public Task<int> AddMissingAsync(
        IReadOnlyList<Recording> recordings,
        IReadOnlyList<Recording> byVoice,
        DateTimeOffset at,
        CancellationToken cancellationToken) =>
        database.InLockedTransactionAsync(
            SpokenLock,
            async cancellation =>
            {
                var spoken = await database.Spoken.Select(row => row.Text).ToHashSetAsync(cancellation);
                var missing = recordings.Where(recording => !spoken.Contains(recording.Text)).ToList();
                var spokenByVoice = (await database.SpokenByVoice.Select(row => new { row.Text, row.Voice }).ToListAsync(cancellation))
                    .Select(row => (row.Text, row.Voice)).ToHashSet();
                var missingByVoice = byVoice
                    .Where(recording => !spokenByVoice.Contains((recording.Text, recording.Voice))).ToList();

                // A recording can be on both lists.
                var all = missing.Concat(missingByVoice).DistinctBy(recording => recording.Hash).ToList();
                var hashes = all.Select(recording => recording.Hash).ToList();
                var known = (await database.Recordings.AsNoTracking()
                    .Where(row => hashes.Contains(row.Hash)).ToListAsync(cancellation))
                    .ToDictionary(row => row.Hash, row => row.ToRecording());
                foreach (var recording in missing.Concat(missingByVoice))
                {
                    RefuseAnother(recording, known.GetValueOrDefault(recording.Hash));
                }

                // The list can say that it's only the text, while the one that would play says more.
                if (missingByVoice.Find(one => known.GetValueOrDefault(one.Hash)?.SaysMoreThanItsText() is true) is { } longer)
                {
                    throw new RecordingNotSavedException(longer.Hash, $"It says more than \"{longer.Text}\", so a talk can't play it");
                }

                database.AddRange(all
                    .Where(recording => !known.ContainsKey(recording.Hash))
                    .Select(recording => StoredRecording.From(recording, at)));
                database.AddRange(missing.Select(recording => new SpokenRow { Text = recording.Text, Hash = recording.Hash }));
                database.AddRange(missingByVoice.Select(
                    recording => new SpokenByVoiceRow { Text = recording.Text, Voice = recording.Voice, Hash = recording.Hash }));
                await database.SaveChangesAsync(cancellation);
                return missing.Count + missingByVoice.Count;
            },
            cancellationToken);

    public async Task<Recording?> FindAsync(string hash, CancellationToken cancellationToken) =>
        (await database.Recordings.AsNoTracking().SingleOrDefaultAsync(row => row.Hash == hash, cancellationToken))?.ToRecording();

    public Task AddAsync(SentRecording sent, DateTimeOffset at, CancellationToken cancellationToken) =>
        database.InLockedTransactionAsync(
            SpokenLock,
            async cancellation =>
            {
                var (recording, time) = (sent.Recording, at.ToUniversalTime());
                var known = await database.Recordings.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.Hash == recording.Hash, cancellation);
                RefuseAnother(recording, known?.ToRecording());
                if (known is null)
                {
                    database.Add(StoredRecording.From(recording, time, sent.MadeFrom));
                    database.Add(StoredChange.OfAddedRecording(time, sent.By, recording));
                    await database.SaveChangesAsync(cancellation);
                }

                return true;
            },
            cancellationToken);

    /// <summary>The database refuses it too, but doesn't say which one it was.</summary>
    private static void RefuseAnother(Recording recording, Recording? known)
    {
        if (known is not null && (known.Text, known.Voice) != (recording.Text, recording.Voice))
        {
            throw new RecordingNotSavedException(
                recording.Hash, $"It's \"{known.Text}\" by {known.Voice}, not \"{recording.Text}\" by {recording.Voice}");
        }
    }
}
