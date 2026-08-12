using System.Runtime.InteropServices;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public sealed class AfcMediaSource : IDeviceMediaSource
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AfcDeviceConnection? _connection;
    private string? _connectedDeviceId;

    public string? ConnectedDeviceId => _connectedDeviceId;

    public async Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = AfcNative.idevice_get_device_list(out var pointer, out var count);
            if (error == -3)
            {
                return (IReadOnlyList<DeviceInfo>)Array.Empty<DeviceInfo>();
            }

            if (error != 0)
            {
                throw new IPhoneDeviceException("아이폰 검색", error);
            }

            try
            {
                var devices = new List<DeviceInfo>();
                for (var index = 0; index < count; index++)
                {
                    var valuePointer = Marshal.ReadIntPtr(pointer, index * IntPtr.Size);
                    if (valuePointer == IntPtr.Zero)
                    {
                        break;
                    }

                    var id = Marshal.PtrToStringUTF8(valuePointer);
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        var suffix = id.Length > 8 ? id[^8..] : id;
                        devices.Add(new DeviceInfo(id, $"iPhone · {suffix}"));
                    }
                }

                return (IReadOnlyList<DeviceInfo>)devices;
            }
            finally
            {
                if (pointer != IntPtr.Zero)
                {
                    AfcNative.idevice_device_list_free(pointer);
                }
            }
        }, cancellationToken);
    }

    public async Task ConnectAsync(string deviceId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await Task.Run(() =>
            {
                _connection?.Dispose();
                _connection = new AfcDeviceConnection(deviceId);
                _connectedDeviceId = deviceId;
            }, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        var deviceId = _connectedDeviceId ?? throw new InvalidOperationException("다시 연결할 아이폰이 없습니다.");
        await ConnectAsync(deviceId, cancellationToken);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _connection?.Dispose();
            _connection = null;
            _connectedDeviceId = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<MediaItem>> EnumerateMediaAsync(
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var connection = _connection ?? throw new InvalidOperationException("아이폰이 연결되지 않았습니다.");
            return await Task.Run(() => connection.EnumerateMedia(progress, cancellationToken), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DownloadFileAsync(
        string remotePath,
        string localPath,
        long resumeOffset,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var connection = _connection ?? throw new InvalidOperationException("아이폰이 연결되지 않았습니다.");
            await Task.Run(
                () => connection.CopyToLocal(remotePath, localPath, resumeOffset, progress, cancellationToken),
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _connection?.Dispose();
            _connection = null;
            _connectedDeviceId = null;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
