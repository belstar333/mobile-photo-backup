using System.Security.Cryptography;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public sealed class BackupEngine(IDeviceMediaSource source)
{
    public async Task<BackupResult> RunAsync(
        IReadOnlyList<MediaItem> items,
        BackupOptions options,
        IProgress<BackupProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DestinationDirectory);
        Directory.CreateDirectory(options.DestinationDirectory);

        var selected = items.Where(item => item.IsSelected).ToList();
        var totalBytes = selected.Sum(item => item.Size);
        var deviceId = source.ConnectedDeviceId ?? throw new InvalidOperationException("아이폰이 연결되지 않았습니다.");
        var journal = new BackupJournal(options.DestinationDirectory);
        var latest = await journal.LoadLatestAsync(deviceId, cancellationToken);
        var completed = 0;
        var skipped = 0;
        var failed = 0;
        var processedBytes = 0L;
        var bytesReadFromDevice = 0L;

        try
        {
            for (var index = 0; index < selected.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = selected[index];
                var destinationRelativePath = BackupPathResolver.GetDestinationRelativePath(item, options.FolderLayout);
                var destinationPath = BackupPathResolver.GetDestinationPath(options.DestinationDirectory, destinationRelativePath);
                var partialPath = destinationPath + ".partial";
                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

                if (ShouldSkipExisting(item, destinationPath, options, latest))
                {
                    item.Status = TransferStatus.Skipped;
                    item.BytesTransferred = item.Size;
                    item.Message = "같은 크기의 완료 파일이 이미 있습니다.";
                    skipped++;
                    processedBytes += item.Size;
                    Report(progress, selected.Count, index + 1, completed, skipped, failed, totalBytes,
                        processedBytes, bytesReadFromDevice, item.Name, $"건너뜀: {destinationRelativePath}");
                    continue;
                }

                if (options.ExistingFilePolicy == ExistingFilePolicy.Overwrite && File.Exists(destinationPath))
                {
                    File.Delete(destinationPath);
                }

                var baseProcessedBytes = processedBytes;
                var retry = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var offset = GetValidPartialLength(partialPath, item.Size);
                    var attemptStartOffset = offset;
                    item.Status = TransferStatus.Transferring;
                    item.BytesTransferred = offset;
                    item.Message = offset > 0 ? $"{offset:N0}바이트부터 이어받는 중" : "전송 중";
                    await journal.AppendAsync(deviceId, item.RemotePath, destinationRelativePath, item.Size, offset,
                        JournalState.Partial, null, null, cancellationToken);

                    try
                    {
                        var fileProgress = new Progress<long>(bytes =>
                        {
                            item.BytesTransferred = bytes;
                            Report(progress, selected.Count, index, completed, skipped, failed, totalBytes,
                                baseProcessedBytes + bytes,
                                bytesReadFromDevice + Math.Max(0, bytes - attemptStartOffset),
                                item.Name,
                                $"전송 중: {destinationRelativePath}");
                        });

                        await source.DownloadFileAsync(
                            item.RemotePath,
                            partialPath,
                            offset,
                            fileProgress,
                            cancellationToken);

                        var actualSize = new FileInfo(partialPath).Length;
                        if (actualSize != item.Size)
                        {
                            throw new IOException($"파일 크기 검증 실패: 기대 {item.Size:N0}, 실제 {actualSize:N0}바이트");
                        }

                        var hash = options.ComputeSha256
                            ? await ComputeSha256Async(partialPath, cancellationToken)
                            : null;

                        File.Move(partialPath, destinationPath, overwrite: true);
                        if (item.ModifiedUtc is { } modified)
                        {
                            File.SetLastWriteTimeUtc(destinationPath, modified.UtcDateTime);
                        }

                        await journal.AppendAsync(deviceId, item.RemotePath, destinationRelativePath, item.Size, item.Size,
                            JournalState.Completed, hash, null, cancellationToken);
                        item.Status = TransferStatus.Completed;
                        item.BytesTransferred = item.Size;
                        item.Message = hash is null ? "크기 검증 완료" : $"SHA-256 {hash[..12]}…";
                        completed++;
                        processedBytes += item.Size;
                        bytesReadFromDevice += Math.Max(0, item.Size - attemptStartOffset);
                        Report(progress, selected.Count, index + 1, completed, skipped, failed, totalBytes,
                            processedBytes, bytesReadFromDevice, item.Name, $"완료: {destinationRelativePath}");
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        item.Status = TransferStatus.Paused;
                        item.Message = "다음 실행에서 이어받을 수 있습니다.";
                        var partialBytes = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
                        bytesReadFromDevice += Math.Max(0, partialBytes - attemptStartOffset);
                        await journal.AppendAsync(deviceId, item.RemotePath, destinationRelativePath, item.Size, partialBytes,
                            JournalState.Partial, null, "사용자 일시정지", CancellationToken.None);
                        throw;
                    }
                    catch (Exception exception) when (retry < options.RetryCount)
                    {
                        var partialBytes = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
                        bytesReadFromDevice += Math.Max(0, partialBytes - attemptStartOffset);
                        retry++;
                        item.Message = $"연결 복구 중 ({retry}/{options.RetryCount}): {exception.Message}";
                        Report(progress, selected.Count, index, completed, skipped, failed, totalBytes,
                            baseProcessedBytes + item.BytesTransferred, bytesReadFromDevice, item.Name, item.Message);

                        var delay = TimeSpan.FromMilliseconds(options.RetryDelay.TotalMilliseconds * Math.Pow(2, retry - 1));
                        await Task.Delay(delay, cancellationToken);
                        await source.ReconnectAsync(cancellationToken);
                    }
                    catch (Exception exception)
                    {
                        item.Status = TransferStatus.Failed;
                        item.Message = exception.Message;
                        var partialBytes = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
                        bytesReadFromDevice += Math.Max(0, partialBytes - attemptStartOffset);
                        await journal.AppendAsync(deviceId, item.RemotePath, destinationRelativePath, item.Size, partialBytes,
                            JournalState.Failed, null, exception.Message, cancellationToken);
                        failed++;
                        processedBytes += partialBytes;
                        Report(progress, selected.Count, index + 1, completed, skipped, failed, totalBytes,
                            processedBytes, bytesReadFromDevice, item.Name, $"실패: {destinationRelativePath} — {exception.Message}");
                        break;
                    }
                }
            }

            return new BackupResult(completed, skipped, failed, false);
        }
        catch (OperationCanceledException)
        {
            return new BackupResult(completed, skipped, failed, true);
        }
    }

    private static bool ShouldSkipExisting(
        MediaItem item,
        string destinationPath,
        BackupOptions options,
        IReadOnlyDictionary<string, JournalEntry> latest)
    {
        if (item.BackupNeed is BackupNeedStatus.Changed or BackupNeedStatus.HashMismatch)
        {
            return false;
        }

        if (options.ExistingFilePolicy != ExistingFilePolicy.SkipExact || !File.Exists(destinationPath))
        {
            return false;
        }

        if (new FileInfo(destinationPath).Length != item.Size)
        {
            return false;
        }

        if (!options.ComputeSha256)
        {
            return true;
        }

        return latest.TryGetValue(item.RemotePath, out var entry)
               && entry.State == JournalState.Completed
               && entry.Size == item.Size
               && !string.IsNullOrWhiteSpace(entry.Sha256)
               && string.Equals(ComputeSha256(destinationPath), entry.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static long GetValidPartialLength(string partialPath, long expectedSize)
    {
        if (!File.Exists(partialPath))
        {
            return 0;
        }

        var length = new FileInfo(partialPath).Length;
        if (length < 0 || length > expectedSize)
        {
            File.Delete(partialPath);
            return 0;
        }

        return length;
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void Report(
        IProgress<BackupProgress>? progress,
        int totalFiles,
        int processedFiles,
        int completed,
        int skipped,
        int failed,
        long totalBytes,
        long processedBytes,
        long bytesReadFromDevice,
        string? currentFile,
        string message) => progress?.Report(new BackupProgress(
            totalFiles,
            processedFiles,
            completed,
            skipped,
            failed,
            totalBytes,
            Math.Clamp(processedBytes, 0, totalBytes),
            Math.Max(0, bytesReadFromDevice),
            currentFile,
            message));
}
