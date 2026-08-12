namespace IPhoneBackup.Core.Services;

public enum ExistingFilePolicy
{
    SkipExact,
    Overwrite
}

public enum BackupFolderLayout
{
    PreserveDcim,
    SeparateByMediaType
}

public sealed record BackupOptions(
    string DestinationDirectory,
    ExistingFilePolicy ExistingFilePolicy = ExistingFilePolicy.SkipExact,
    bool ComputeSha256 = false,
    int RetryCount = 4,
    TimeSpan? InitialRetryDelay = null,
    BackupFolderLayout FolderLayout = BackupFolderLayout.PreserveDcim)
{
    public TimeSpan RetryDelay => InitialRetryDelay ?? TimeSpan.FromSeconds(2);
}

public sealed record BackupProgress(
    int TotalFiles,
    int ProcessedFiles,
    int CompletedFiles,
    int SkippedFiles,
    int FailedFiles,
    long TotalBytes,
    long ProcessedBytes,
    long BytesReadFromDevice,
    string? CurrentFile,
    string Message)
{
    public double Percent => TotalBytes <= 0
        ? (TotalFiles <= 0 ? 0 : ProcessedFiles * 100d / TotalFiles)
        : Math.Clamp(ProcessedBytes * 100d / TotalBytes, 0, 100);
}

public sealed record BackupResult(int CompletedFiles, int SkippedFiles, int FailedFiles, bool WasCancelled);
