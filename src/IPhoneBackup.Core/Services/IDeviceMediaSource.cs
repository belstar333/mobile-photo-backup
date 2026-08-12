using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public sealed record ScanProgress(int DirectoryCount, int FileCount, string CurrentPath);

public interface IDeviceMediaSource : IAsyncDisposable
{
    string? ConnectedDeviceId { get; }
    Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken);
    Task ConnectAsync(string deviceId, CancellationToken cancellationToken);
    Task ReconnectAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<MediaItem>> EnumerateMediaAsync(
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken);
    Task DownloadFileAsync(
        string remotePath,
        string localPath,
        long resumeOffset,
        IProgress<long>? progress,
        CancellationToken cancellationToken);
}

