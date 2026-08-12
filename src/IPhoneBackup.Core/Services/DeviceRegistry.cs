using System.Text.Json;

namespace IPhoneBackup.Core.Services;

public sealed record RegisteredDevice(
    string DeviceId,
    string DisplayName,
    string? BackupPath,
    DateTimeOffset FirstSeenUtc,
    DateTimeOffset LastSeenUtc,
    DateTimeOffset? LastBackupUtc,
    int LastScanFileCount = 0,
    double LastScanDurationSeconds = 0);

public sealed class DeviceRegistry
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public DeviceRegistry(string path)
    {
        _path = path;
    }

    public async Task<RegisteredDevice?> FindAsync(string deviceId, CancellationToken cancellationToken)
    {
        var devices = await LoadAsync(cancellationToken);
        return devices.FirstOrDefault(device => device.DeviceId == deviceId);
    }

    public async Task RememberSeenAsync(
        string deviceId,
        string displayName,
        string? backupPath,
        CancellationToken cancellationToken)
    {
        await UpdateAsync(deviceId, displayName, backupPath, null, null, null, cancellationToken);
    }

    public async Task RememberBackupAsync(
        string deviceId,
        string displayName,
        string backupPath,
        DateTimeOffset completedUtc,
        CancellationToken cancellationToken)
    {
        await UpdateAsync(deviceId, displayName, backupPath, completedUtc, null, null, cancellationToken);
    }

    public async Task RememberScanAsync(
        string deviceId,
        string displayName,
        int fileCount,
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        await UpdateAsync(
            deviceId,
            displayName,
            null,
            null,
            Math.Max(0, fileCount),
            Math.Max(0, duration.TotalSeconds),
            cancellationToken);
    }

    private async Task UpdateAsync(
        string deviceId,
        string displayName,
        string? backupPath,
        DateTimeOffset? lastBackupUtc,
        int? lastScanFileCount,
        double? lastScanDurationSeconds,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var devices = (await LoadCoreAsync(cancellationToken)).ToList();
            var existingIndex = devices.FindIndex(device => device.DeviceId == deviceId);
            var now = DateTimeOffset.UtcNow;
            var updated = existingIndex >= 0
                ? devices[existingIndex] with
                {
                    DisplayName = displayName,
                    BackupPath = backupPath ?? devices[existingIndex].BackupPath,
                    LastSeenUtc = now,
                    LastBackupUtc = lastBackupUtc ?? devices[existingIndex].LastBackupUtc,
                    LastScanFileCount = lastScanFileCount ?? devices[existingIndex].LastScanFileCount,
                    LastScanDurationSeconds = lastScanDurationSeconds ?? devices[existingIndex].LastScanDurationSeconds
                }
                : new RegisteredDevice(
                    deviceId,
                    displayName,
                    backupPath,
                    now,
                    now,
                    lastBackupUtc,
                    lastScanFileCount ?? 0,
                    lastScanDurationSeconds ?? 0);

            if (existingIndex >= 0)
            {
                devices[existingIndex] = updated;
            }
            else
            {
                devices.Add(updated);
            }

            await SaveCoreAsync(devices, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<RegisteredDevice>> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await LoadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<RegisteredDevice>> LoadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            await using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read,
                16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<List<RegisteredDevice>>(stream, _jsonOptions, cancellationToken)
                   ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task SaveCoreAsync(IReadOnlyList<RegisteredDevice> devices, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporaryPath = _path + ".tmp";
        await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                         16 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(stream, devices, _jsonOptions, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, _path, overwrite: true);
    }
}
