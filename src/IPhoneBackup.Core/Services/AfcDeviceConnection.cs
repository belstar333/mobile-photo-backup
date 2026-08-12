using System.Globalization;
using System.Runtime.InteropServices;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

internal sealed class AfcDeviceConnection : IDisposable
{
    private const int UsbMuxLookup = 1 << 1;
    private const int ReadOnlyMode = 1;
    private IntPtr _device;
    private IntPtr _client;
    private bool _disposed;

    public AfcDeviceConnection(string deviceId)
    {
        var deviceError = AfcNative.idevice_new_with_options(out _device, deviceId, UsbMuxLookup);
        if (deviceError != 0 || _device == IntPtr.Zero)
        {
            throw new IPhoneDeviceException("아이폰 연결", deviceError);
        }

        var afcError = AfcNative.afc_client_start_service(_device, out _client, "IPhoneBackup");
        if (afcError != 0 || _client == IntPtr.Zero)
        {
            AfcNative.idevice_free(_device);
            _device = IntPtr.Zero;
            throw new AfcException("AFC 서비스 시작", afcError);
        }
    }

    public IReadOnlyList<MediaItem> EnumerateMedia(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var results = new List<MediaItem>();
        var directoryCount = 0;
        EnumerateDirectory("/DCIM", "DCIM", results, ref directoryCount, progress, cancellationToken);
        return results
            .OrderBy(item => item.ModifiedUtc)
            .ThenBy(item => item.RemotePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void CopyToLocal(
        string remotePath,
        string localPath,
        long resumeOffset,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        var openError = AfcNative.afc_file_open(_client, remotePath, ReadOnlyMode, out var handle);
        if (openError != 0)
        {
            throw new AfcException($"파일 열기 ({remotePath})", openError);
        }

        try
        {
            if (resumeOffset > 0)
            {
                var seekError = AfcNative.afc_file_seek(_client, handle, resumeOffset, 0);
                if (seekError != 0)
                {
                    throw new AfcException("이어받기 위치 이동", seekError);
                }
            }

            using var destination = new FileStream(
                localPath,
                FileMode.OpenOrCreate,
                FileAccess.Write,
                FileShare.Read,
                1024 * 1024,
                FileOptions.SequentialScan);
            destination.SetLength(resumeOffset);
            destination.Position = resumeOffset;

            var buffer = new byte[1024 * 1024];
            var transferred = resumeOffset;
            progress?.Report(transferred);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var readError = AfcNative.afc_file_read(_client, handle, buffer, (uint)buffer.Length, out var bytesRead);
                if (readError != 0)
                {
                    throw new AfcException("아이폰 파일 읽기", readError);
                }

                if (bytesRead == 0)
                {
                    break;
                }

                destination.Write(buffer, 0, checked((int)bytesRead));
                transferred += bytesRead;
                progress?.Report(transferred);
            }

            destination.Flush(flushToDisk: true);
        }
        finally
        {
            AfcNative.afc_file_close(_client, handle);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_client != IntPtr.Zero)
        {
            AfcNative.afc_client_free(_client);
            _client = IntPtr.Zero;
        }

        if (_device != IntPtr.Zero)
        {
            AfcNative.idevice_free(_device);
            _device = IntPtr.Zero;
        }
    }

    private void EnumerateDirectory(
        string remoteDirectory,
        string relativeDirectory,
        List<MediaItem> results,
        ref int directoryCount,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = ReadStringList(() =>
        {
            var error = AfcNative.afc_read_directory(_client, remoteDirectory, out var pointer);
            return (error, pointer);
        }, $"폴더 읽기 ({remoteDirectory})");

        directoryCount++;
        progress?.Report(new ScanProgress(directoryCount, results.Count, remoteDirectory));

        foreach (var name in entries.Where(name => name is not "." and not ".."))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remotePath = remoteDirectory.TrimEnd('/') + "/" + name;
            var relativePath = relativeDirectory.TrimEnd('/') + "/" + name;
            var info = GetFileInfo(remotePath);
            if (!info.TryGetValue("st_ifmt", out var type))
            {
                continue;
            }

            if (string.Equals(type, "S_IFDIR", StringComparison.Ordinal))
            {
                EnumerateDirectory(remotePath, relativePath, results, ref directoryCount, progress, cancellationToken);
                continue;
            }

            if (!string.Equals(type, "S_IFREG", StringComparison.Ordinal))
            {
                continue;
            }

            _ = long.TryParse(info.GetValueOrDefault("st_size"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var size);
            var modified = ParseNanosecondTimestamp(info.GetValueOrDefault("st_mtime"));
            results.Add(new MediaItem
            {
                RemotePath = remotePath,
                RelativePath = relativePath,
                Name = name,
                Size = size,
                ModifiedUtc = modified,
                Kind = GetMediaKind(name)
            });
            progress?.Report(new ScanProgress(directoryCount, results.Count, remotePath));
        }
    }

    private Dictionary<string, string> GetFileInfo(string remotePath)
    {
        ThrowIfDisposed();
        var error = AfcNative.afc_get_file_info(_client, remotePath, out var pointer);
        if (error != 0)
        {
            throw new AfcException($"파일 정보 읽기 ({remotePath})", error);
        }

        try
        {
            var values = ReadPointerArray(pointer);
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index + 1 < values.Count; index += 2)
            {
                result[values[index]] = values[index + 1];
            }

            return result;
        }
        finally
        {
            AfcNative.afc_dictionary_free(pointer);
        }
    }

    private static IReadOnlyList<string> ReadStringList(Func<(int Error, IntPtr Pointer)> read, string operation)
    {
        var (error, pointer) = read();
        if (error != 0 || pointer == IntPtr.Zero)
        {
            throw new AfcException(operation, error);
        }

        try
        {
            return ReadPointerArray(pointer);
        }
        finally
        {
            AfcNative.afc_dictionary_free(pointer);
        }
    }

    private static List<string> ReadPointerArray(IntPtr pointer)
    {
        var result = new List<string>();
        for (var index = 0; ; index++)
        {
            var valuePointer = Marshal.ReadIntPtr(pointer, index * IntPtr.Size);
            if (valuePointer == IntPtr.Zero)
            {
                break;
            }

            var value = Marshal.PtrToStringUTF8(valuePointer);
            if (string.IsNullOrEmpty(value))
            {
                break;
            }

            result.Add(value);
        }

        return result;
    }

    private static DateTimeOffset? ParseNanosecondTimestamp(string? value)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nanoseconds))
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(nanoseconds / 1_000_000);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static MediaKind GetMediaKind(string name)
    {
        var extension = Path.GetExtension(name).ToUpperInvariant();
        return extension switch
        {
            ".HEIC" or ".HEIF" or ".JPG" or ".JPEG" or ".PNG" or ".DNG" or ".GIF" or ".TIF" or ".TIFF" => MediaKind.Photo,
            ".MOV" or ".MP4" or ".M4V" or ".AVI" => MediaKind.Video,
            ".AAE" or ".XMP" => MediaKind.Sidecar,
            _ => MediaKind.Other
        };
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
