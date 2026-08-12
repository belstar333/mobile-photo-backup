using System.Security.Cryptography;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public enum BackupAnalysisMode
{
    Quick,
    Precise
}

public sealed record BackupAnalysisProgress(int Processed, int Total, string CurrentFile);

public sealed record BackupAnalysisResult(
    int TotalFiles,
    int NewFiles,
    int CurrentFiles,
    int MissingFiles,
    int ChangedFiles,
    int HashMismatchFiles,
    long RequiredBytes,
    DateTimeOffset? LastBackupUtc,
    DateTimeOffset? EarliestMediaUtc,
    DateTimeOffset? LatestMediaUtc,
    IReadOnlyDictionary<string, int> ExtensionCounts)
{
    public int RequiredFiles => NewFiles + MissingFiles + ChangedFiles + HashMismatchFiles;
}

public sealed class BackupAnalyzer
{
    public async Task<BackupAnalysisResult> AnalyzeAsync(
        IReadOnlyList<MediaItem> items,
        string destinationDirectory,
        string deviceId,
        BackupAnalysisMode mode,
        IProgress<BackupAnalysisProgress>? progress,
        CancellationToken cancellationToken) =>
        await AnalyzeAsync(items, destinationDirectory, deviceId, mode, BackupFolderLayout.PreserveDcim,
            progress, cancellationToken);

    public async Task<BackupAnalysisResult> AnalyzeAsync(
        IReadOnlyList<MediaItem> items,
        string destinationDirectory,
        string deviceId,
        BackupAnalysisMode mode,
        BackupFolderLayout folderLayout,
        IProgress<BackupAnalysisProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var journal = new BackupJournal(destinationDirectory);
        var latest = await journal.LoadLatestAsync(deviceId, cancellationToken);
        var newFiles = 0;
        var currentFiles = 0;
        var missingFiles = 0;
        var changedFiles = 0;
        var hashMismatchFiles = 0;
        var requiredBytes = 0L;
        var extensionCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < items.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index > 0 && index % 128 == 0)
            {
                await Task.Yield();
            }

            var item = items[index];
            var extension = Path.GetExtension(item.Name).TrimStart('.').ToUpperInvariant();
            extension = string.IsNullOrWhiteSpace(extension) ? "기타" : extension;
            extensionCounts[extension] = extensionCounts.GetValueOrDefault(extension) + 1;

            var destinationPath = BackupPathResolver.GetDestinationPath(destinationDirectory, item, folderLayout);
            latest.TryGetValue(item.RemotePath, out var entry);

            if (!File.Exists(destinationPath))
            {
                if (entry?.State == JournalState.Completed)
                {
                    item.BackupNeed = BackupNeedStatus.MissingBackup;
                    item.Message = "저널에는 완료로 기록됐지만 PC 백업본이 없습니다.";
                    missingFiles++;
                }
                else
                {
                    item.BackupNeed = BackupNeedStatus.New;
                    item.Message = "이전에 백업한 기록이 없는 새 항목입니다.";
                    newFiles++;
                }

                requiredBytes += item.Size;
            }
            else if (new FileInfo(destinationPath).Length != item.Size ||
                     (entry is not null && entry.Size != item.Size))
            {
                item.BackupNeed = BackupNeedStatus.Changed;
                item.Message = "아이폰 원본과 PC 백업본의 크기가 다릅니다.";
                changedFiles++;
                requiredBytes += item.Size;
            }
            else if (mode == BackupAnalysisMode.Precise && !string.IsNullOrWhiteSpace(entry?.Sha256))
            {
                var localHash = await ComputeSha256Async(destinationPath, cancellationToken);
                if (!string.Equals(localHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    item.BackupNeed = BackupNeedStatus.HashMismatch;
                    item.Message = "PC 백업본의 SHA-256이 완료 기록과 다릅니다.";
                    hashMismatchFiles++;
                    requiredBytes += item.Size;
                }
                else
                {
                    item.BackupNeed = BackupNeedStatus.Current;
                    item.Message = "크기와 SHA-256 검증이 정상입니다.";
                    currentFiles++;
                }
            }
            else
            {
                item.BackupNeed = BackupNeedStatus.Current;
                item.Message = entry?.State == JournalState.Completed
                    ? "완료 기록과 PC 백업본 크기가 일치합니다."
                    : "동일 경로에 같은 크기의 기존 파일이 있습니다.";
                currentFiles++;
            }

            item.IsSelected = item.IsBackupNeeded;
            progress?.Report(new BackupAnalysisProgress(index + 1, items.Count, item.Name));
        }

        var completedEntries = latest.Values.Where(entry => entry.State == JournalState.Completed).ToList();
        var dates = items.Where(item => item.ModifiedUtc.HasValue).Select(item => item.ModifiedUtc!.Value).ToList();
        return new BackupAnalysisResult(
            items.Count,
            newFiles,
            currentFiles,
            missingFiles,
            changedFiles,
            hashMismatchFiles,
            requiredBytes,
            completedEntries.Count == 0 ? null : completedEntries.Max(entry => entry.TimestampUtc),
            dates.Count == 0 ? null : dates.Min(),
            dates.Count == 0 ? null : dates.Max(),
            extensionCounts.OrderByDescending(pair => pair.Value)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase));
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
