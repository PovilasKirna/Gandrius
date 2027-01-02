using System.Security.Cryptography;
using System.Text;
using Gandrius.Application.Recordings;
using Microsoft.Extensions.DependencyInjection;

namespace Gandrius.Tests.Support;

/// <summary>In place of ElevenLabs, the cutter and the store. Nothing here costs credits.</summary>
internal sealed class FakeVoices : ISpeechMaker, ISentenceCutter, IRecordingFiles
{
    public List<string> Read { get; } = [];

    public List<RecordingFile> Saved { get; } = [];

    public SpeechProblem? Problem { get; set; }

    public bool HasPause { get; set; } = true;

    public bool TakesFiles { get; set; } = true;

    public bool CanMake { get; set; } = true;

    public bool CanSave => true;

    /// <summary>Until then, nothing is answered.</summary>
    public Task Ready { get; set; } = Task.CompletedTask;

    /// <summary>What happens between the order and the sound.</summary>
    public Func<Task>? WhileReading { get; set; }

    /// <summary>What happens between the sound and the file.</summary>
    public Func<Task>? WhileSaving { get; set; }

    public void AddTo(IServiceCollection services) => services
        .AddSingleton<ISpeechMaker>(this)
        .AddSingleton<ISentenceCutter>(this)
        .AddSingleton<IRecordingFiles>(this);

    public async Task<Speech> ReadAsync(string text, Voice voice, CancellationToken cancellationToken)
    {
        lock (Read)
        {
            Read.Add($"{voice}: {text}");
        }

        await Ready.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await (WhileReading?.Invoke() ?? Task.CompletedTask);
        return Problem is { } problem
            ? throw new SpeechNotMadeException(problem, "The test wants it")
            : new Speech(RandomNumberGenerator.GetBytes(16), text.Length);
    }

    public ReadOnlyMemory<byte>? KeepLast(ReadOnlyMemory<byte> mp3, int sentences) =>
        HasPause ? new([.. Encoding.UTF8.GetBytes($"last of {sentences} "), .. mp3.Span]) : (ReadOnlyMemory<byte>?)null;

    public Task<IReadOnlySet<string>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());

    public async Task SaveAsync(RecordingFile file, CancellationToken cancellationToken)
    {
        await (WhileSaving?.Invoke() ?? Task.CompletedTask);
        if (!TakesFiles)
        {
            throw new RecordingNotSavedException(file.Hash, "The test wants it");
        }

        Saved.Add(file);
    }
}
