using System.Security.Cryptography;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public enum OutboundConflictPolicy
{
    SkipExactAndRename,
    Overwrite
}

public sealed record OutboundTransferProgress(
    int TotalFiles,
    int ProcessedFiles,
    int CompletedFiles,
    int SkippedFiles,
    int FailedFiles,
    long TotalBytes,
    long ProcessedBytes,
    string? CurrentPath,
    TransferStatus CurrentStatus,
    string Message)
{
    public double Percent => TotalBytes > 0
        ? Math.Clamp(ProcessedBytes * 100d / TotalBytes, 0, 100)
        : TotalFiles > 0
            ? Math.Clamp(ProcessedFiles * 100d / TotalFiles, 0, 100)
            : 0;
}

public sealed record OutboundTransferResult(
    int CompletedFiles,
    int SkippedFiles,
    int FailedFiles,
    long CopiedBytes,
    bool WasCancelled,
    string Destination);

public sealed class LocalFolderExportService
{
    public async Task<OutboundTransferResult> TransferAsync(
        IReadOnlyList<string> sourcePaths,
        string destinationDirectory,
        OutboundConflictPolicy conflictPolicy,
        bool verifySha256,
        IProgress<OutboundTransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        var files = sourcePaths
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => new FileInfo(path))
            .ToList();
        Directory.CreateDirectory(destinationDirectory);

        var totalBytes = files.Sum(file => file.Length);
        long processedBytes = 0;
        long copiedBytes = 0;
        var completed = 0;
        var skipped = 0;
        var failed = 0;

        try
        {
            foreach (var source in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var destinationPath = Path.Combine(destinationDirectory, source.Name);
                if (conflictPolicy == OutboundConflictPolicy.SkipExactAndRename && File.Exists(destinationPath))
                {
                    if (new FileInfo(destinationPath).Length == source.Length)
                    {
                        skipped++;
                        processedBytes += source.Length;
                        Report(source.FullName, TransferStatus.Skipped, "같은 크기 파일 건너뜀");
                        continue;
                    }

                    destinationPath = GetUniquePath(destinationDirectory, source.Name);
                }

                var partialPath = destinationPath + ".partial";
                try
                {
                    if (File.Exists(partialPath))
                    {
                        File.Delete(partialPath);
                    }

                    await using (var input = new FileStream(
                                     source.FullName,
                                     FileMode.Open,
                                     FileAccess.Read,
                                     FileShare.Read,
                                     1024 * 1024,
                                     FileOptions.Asynchronous | FileOptions.SequentialScan))
                    await using (var output = new FileStream(
                                     partialPath,
                                     FileMode.Create,
                                     FileAccess.Write,
                                     FileShare.Read,
                                     1024 * 1024,
                                     FileOptions.Asynchronous | FileOptions.SequentialScan))
                    {
                        var buffer = new byte[1024 * 1024];
                        long currentBytes = 0;
                        while (true)
                        {
                            var read = await input.ReadAsync(buffer, cancellationToken);
                            if (read == 0)
                            {
                                break;
                            }

                            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                            currentBytes += read;
                            Report(source.FullName, TransferStatus.Transferring, $"복사 중 · {source.Name}", currentBytes);
                        }

                        await output.FlushAsync(cancellationToken);
                    }

                    if (new FileInfo(partialPath).Length != source.Length)
                    {
                        throw new IOException($"{source.Name} 크기 검증에 실패했습니다.");
                    }

                    if (verifySha256)
                    {
                        var sourceHash = await ComputeSha256Async(source.FullName, cancellationToken);
                        var copiedHash = await ComputeSha256Async(partialPath, cancellationToken);
                        if (!CryptographicOperations.FixedTimeEquals(sourceHash, copiedHash))
                        {
                            throw new IOException($"{source.Name} SHA-256 검증에 실패했습니다.");
                        }
                    }

                    File.Move(partialPath, destinationPath, overwrite: true);
                    File.SetLastWriteTimeUtc(destinationPath, source.LastWriteTimeUtc);
                    completed++;
                    copiedBytes += source.Length;
                    processedBytes += source.Length;
                    Report(source.FullName, TransferStatus.Completed, $"완료 · {source.Name}");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failed++;
                    processedBytes += source.Length;
                    Report(source.FullName, TransferStatus.Failed, exception.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return new OutboundTransferResult(
                completed,
                skipped,
                failed,
                copiedBytes,
                true,
                destinationDirectory);
        }

        return new OutboundTransferResult(
            completed,
            skipped,
            failed,
            copiedBytes,
            false,
            destinationDirectory);

        void Report(
            string path,
            TransferStatus status,
            string message,
            long currentFileBytes = 0) =>
            progress?.Report(new OutboundTransferProgress(
                files.Count,
                completed + skipped + failed,
                completed,
                skipped,
                failed,
                totalBytes,
                Math.Min(totalBytes, processedBytes + currentFileBytes),
                path,
                status,
                message));
    }

    private static string GetUniquePath(string directory, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var index = 1; index < 100_000; index++)
        {
            var candidate = Path.Combine(directory, $"{stem} ({index}){extension}");
            if (!File.Exists(candidate) && !File.Exists(candidate + ".partial"))
            {
                return candidate;
            }
        }

        throw new IOException($"{fileName}의 사용 가능한 파일명을 만들지 못했습니다.");
    }

    private static async Task<byte[]> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await SHA256.HashDataAsync(stream, cancellationToken);
    }
}
