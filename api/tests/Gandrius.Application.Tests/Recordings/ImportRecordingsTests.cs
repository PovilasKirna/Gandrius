using System.Text;
using Gandrius.Application.Recordings;

namespace Gandrius.Application.Tests.Recordings;

public sealed class ImportRecordingsTests
{
    private static readonly RecordingFile CatSound = Sound("cat"), DogSound = Sound("dog");
    private static readonly Recording Cat = Of("katė", CatSound), Dog = Of("šuo", DogSound);

    private readonly FakeStore _store = new();
    private readonly FakeFiles _files = new();

    [Fact]
    public async Task TheStoreGetsTheFilesItDoesNotHave()
    {
        _files.Hashes.Add(Cat.Hash);

        Assert.Equal(new ImportedRecordings(2, 1), await ImportAsync(Cat, Dog));

        Assert.Equal([Dog.Hash], _files.Saved);
        Assert.Equal([Cat, Dog], _store.Spoken);
    }

    [Fact]
    public async Task ATextKeepsTheRecordingItHas()
    {
        _store.Spoken.Add(Cat);

        Assert.Equal(new ImportedRecordings(0, 0), await ImportAsync(Of("katė", DogSound)));

        Assert.Equal([Cat], _store.Spoken);
        Assert.Equal(0, _files.TimesListed); // Each deployment does this, and asking the store counts.
    }

    [Fact]
    public async Task ALineOfATalkGetsTheOneInItsVoice()
    {
        var byRima = Cat with { Voice = Voice.Rima };
        _store.Spoken.Add(Cat);
        _store.SpokenByVoice.Add(byRima);

        // The same sound can be on both lists, and is saved once.
        Assert.Equal(new ImportedRecordings(3, 2), await ImportAsync([Cat, Dog], [byRima, Cat, Dog]));

        Assert.Equal([Cat, Dog], _store.Spoken);
        Assert.Equal([byRima, Cat, Dog], _store.SpokenByVoice);
        Assert.Equal(2, _files.Saved.Distinct().Count());
    }

    [Fact]
    public async Task TheListsSayTheSameAboutOneSound()
    {
        foreach (var other in (Recording[])
            [Cat with { Text = "namas" }, Cat with { Voice = Voice.Rima }, Cat with { Way = RecordingWay.Sentence }])
        {
            var problem = await Assert.ThrowsAsync<RecordingNotSavedException>(() => ImportAsync([other], [Cat]));
            Assert.Contains(Cat.Hash, problem.Message, StringComparison.Ordinal);
            Assert.EndsWith(
                $"as \"{other.Text}\" by {other.Voice} ({other.Way}) and as \"katė\" by Alice (Alone)",
                problem.Message,
                StringComparison.Ordinal);
        }

        Assert.Empty(_files.Saved);
        Assert.Empty(_store.Spoken);
    }

    [Fact]
    public async Task WithoutAKeyOnlyTheListIsAdded()
    {
        _files.CanSave = false;

        Assert.Equal(new ImportedRecordings(2, 0), await ImportAsync(Cat, Dog));

        Assert.Empty(_files.Saved);
    }

    [Fact]
    public async Task NoTextPlaysAFileThatIsNotThere()
    {
        _files.Refused = Dog.Hash;

        await Assert.ThrowsAsync<RecordingNotSavedException>(() => ImportAsync(Cat, Dog));

        Assert.Empty(_store.Spoken);
    }

    [Fact]
    public async Task ASoundThatIsMissingOrAnotherOneStopsIt()
    {
        var missing = await Assert.ThrowsAsync<RecordingNotSavedException>(() => ImportAsync(Of("namas", Sound("house"))));
        var other = await Assert.ThrowsAsync<RecordingNotSavedException>(() => ImportAsync(Of("šuo", CatSound)));

        Assert.EndsWith("The sound of \"namas\" is missing", missing.Message, StringComparison.Ordinal);
        Assert.EndsWith("The sound of \"šuo\" is another one", other.Message, StringComparison.Ordinal);
        Assert.Empty(_store.Spoken);
    }

    private Task<ImportedRecordings> ImportAsync(params Recording[] list) => ImportAsync(list, []);

    private Task<ImportedRecordings> ImportAsync(Recording[] list, Recording[] byVoice) =>
        new ImportRecordings(_store, _files, TimeProvider.System).ExecuteAsync(
            list,
            byVoice,
            recording => recording.Text switch
            {
                "katė" => CatSound,
                "šuo" => DogSound,
                _ => null,
            },
            default);

    private static RecordingFile Sound(string content) => new(Encoding.UTF8.GetBytes(content));

    private static Recording Of(string text, RecordingFile sound) =>
        new(text, sound.Hash, Voice.Alice, RecordingWay.Alone);

    private sealed class FakeStore : IRecordingStore
    {
        public List<Recording> Spoken { get; } = [];

        public List<Recording> SpokenByVoice { get; } = [];

        public Task<IReadOnlyList<Recording>> ListSpokenAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Recording>>(Spoken);

        public Task<IReadOnlyList<Recording>> ListSpokenByVoiceAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Recording>>(SpokenByVoice);

        public Task<int> AddMissingAsync(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<Recording> byVoice,
            DateTimeOffset at,
            CancellationToken cancellationToken)
        {
            Spoken.AddRange(recordings);
            SpokenByVoice.AddRange(byVoice);
            return Task.FromResult(recordings.Count + byVoice.Count);
        }

        public Task<Recording?> FindAsync(string hash, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task AddAsync(SentRecording sent, DateTimeOffset at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeFiles : IRecordingFiles
    {
        public bool CanSave { get; set; } = true;

        public HashSet<string> Hashes { get; } = [];

        public List<string> Saved { get; } = [];

        public string? Refused { get; set; }

        public int TimesListed { get; private set; }

        public Task<IReadOnlySet<string>> ListAsync(CancellationToken cancellationToken)
        {
            TimesListed++;
            return Task.FromResult<IReadOnlySet<string>>(Hashes);
        }

        public Task SaveAsync(RecordingFile file, CancellationToken cancellationToken)
        {
            if (file.Hash == Refused)
            {
                throw new RecordingNotSavedException(file.Hash, "No");
            }

            Saved.Add(file.Hash);
            return Task.CompletedTask;
        }
    }
}
