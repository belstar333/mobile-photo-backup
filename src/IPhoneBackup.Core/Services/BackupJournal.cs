using System.Text.Json;

namespace IPhoneBackup.Core.Services;

public enum JournalState
{
    Partial,
    Completed,
    Failed
}

public sealed record JournalEntry(
    int Version,
    string DeviceId,
    string RemotePath,
    string RelativePath,
    long Size,
    long Bytes,
    JournalState State,
    string? Sha256,
    string? Error,
    DateTimeOffset TimestampUtc);

public sealed class BackupJournal
{
    private const int CurrentVersion = 1;
    private readonly string _journalPath;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public BackupJournal(string destinationDirectory)
    {
        _journalPath = Path.Combine(destinationDirectory, ".iphone-backup", "journal.jsonl");
    }

    public async Task<IReadOnlyDictionary<string, JournalEntry>> LoadLatestAsync(
        string deviceId,
        CancellationToken cancellationToken)
    {
        var latest = new Dictionary<string, JournalEntry>(StringComparer.Ordinal);
        if (!File.Exists(_journalPath))
        {
            return latest;
        }

        using var stream = new FileStream(
            _journalPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                var entry = JsonSerializer.Deserialize<JournalEntry>(line, _jsonOptions);
                if (entry is not null && entry.Version == CurrentVersion && entry.DeviceId == deviceId)
                {
                    latest[entry.RemotePath] = entry;
                }
            }
            catch (JsonException)
            {
                // A power loss can leave the final JSONL record truncated. Earlier records remain valid.
            }
        }

        return latest;
    }

    public async Task AppendAsync(
        string deviceId,
        string remotePath,
        string relativePath,
        long size,
        long bytes,
        JournalState state,
        string? sha256,
        string? error,
        CancellationToken cancellationToken)
    {
        var entry = new JournalEntry(
            CurrentVersion,
            deviceId,
            remotePath,
            relativePath,
            size,
            bytes,
            state,
            sha256,
            error,
            DateTimeOffset.UtcNow);

        var line = JsonSerializer.Serialize(entry, _jsonOptions) + Environment.NewLine;
        Directory.CreateDirectory(Path.GetDirectoryName(_journalPath)!);

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var stream = new FileStream(
                _journalPath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read,
                16 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(line.AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}

