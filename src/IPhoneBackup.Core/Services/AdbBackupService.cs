using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public sealed record AdbDeviceInfo(
    string Serial,
    string State,
    string DisplayName,
    string? Product = null,
    string? TransportId = null)
{
    public bool IsAuthorized => State.Equals("device", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => IsAuthorized
        ? $"{DisplayName} · {Serial}"
        : $"{DisplayName} · {GetStateLabel(State)}";

    private static string GetStateLabel(string state) => state.ToLowerInvariant() switch
    {
        "unauthorized" => "휴대폰에서 USB 디버깅 허용 필요",
        "offline" => "오프라인",
        "no permissions" => "권한 없음",
        _ => state
    };
}

public sealed record AdbMediaFile(
    string RemotePath,
    string RelativePath,
    string Name,
    long Size,
    DateTimeOffset? ModifiedUtc,
    MediaKind Kind,
    string DestinationPath,
    bool IsAlreadyBackedUp);

public sealed record AdbScanResult(
    AdbDeviceInfo Device,
    string DestinationDirectory,
    IReadOnlyList<AdbMediaFile> Files,
    int ExistingFiles,
    long ExistingBytes)
{
    public IReadOnlyList<AdbMediaFile> PendingFiles => Files.Where(file => !file.IsAlreadyBackedUp).ToArray();
    public int TotalFiles => Files.Count;
    public long TotalBytes => Files.Sum(file => file.Size);
    public int PendingFileCount => TotalFiles - ExistingFiles;
    public long PendingBytes => TotalBytes - ExistingBytes;
}

public sealed record AdbBackupProgress(
    string Stage,
    int ProcessedFiles,
    int TotalFiles,
    long ProcessedBytes,
    long TotalBytes,
    string? CurrentFile,
    string Message)
{
    public double Percent => TotalBytes > 0
        ? Math.Clamp(ProcessedBytes * 100d / TotalBytes, 0, 100)
        : TotalFiles > 0
            ? Math.Clamp(ProcessedFiles * 100d / TotalFiles, 0, 100)
            : 0;
}

public sealed record AdbBackupResult(
    int CompletedFiles,
    int SkippedFiles,
    long CopiedBytes,
    string DestinationDirectory,
    bool WasCancelled);

public sealed record AdbCommandResult(int ExitCode, string StandardOutput, string StandardError);

public interface IAdbCommandRunner
{
    Task<AdbCommandResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken);

    Task<AdbCommandResult> PullAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        string partialPath,
        IProgress<long>? progress,
        CancellationToken cancellationToken);

    Task<AdbCommandResult> PushAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        IProgress<double>? progress,
        CancellationToken cancellationToken);
}

public static class AdbLocator
{
    public static string? FindExecutable(string? preferredPath = null)
    {
        foreach (var candidate in GetCandidates(preferredPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private static IEnumerable<string> GetCandidates(string? preferredPath)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath))
        {
            yield return preferredPath;
        }

        yield return Path.Combine(AppContext.BaseDirectory, "adb.exe");
        yield return Path.Combine(AppContext.BaseDirectory, "platform-tools", "adb.exe");

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            yield return Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe");
        }

        foreach (var variable in new[] { "ANDROID_SDK_ROOT", "ANDROID_HOME" })
        {
            var sdkRoot = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(sdkRoot))
            {
                yield return Path.Combine(sdkRoot, "platform-tools", "adb.exe");
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            yield return Path.Combine(directory.Trim('"'), "adb.exe");
        }
    }
}

public sealed class AdbBackupService
{
    public static readonly IReadOnlyList<string> DefaultMediaRoots =
        ["/sdcard/DCIM", "/sdcard/Pictures", "/sdcard/Movies"];

    private static readonly HashSet<string> PhotoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".heic", ".heif", ".png", ".gif", ".webp", ".dng", ".raw", ".bmp", ".tif", ".tiff", ".avif"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".m4v", ".3gp", ".3g2", ".mkv", ".webm", ".avi", ".mts", ".m2ts"
    };

    private static readonly HashSet<string> SidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xmp", ".aae", ".json", ".dop", ".pp3"
    };

    private readonly string _adbExecutablePath;
    private readonly IAdbCommandRunner _runner;

    public AdbBackupService(string adbExecutablePath, IAdbCommandRunner? runner = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbExecutablePath);
        _adbExecutablePath = adbExecutablePath;
        _runner = runner ?? new AdbProcessRunner();
    }

    public async Task<string> GetVersionAsync(CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(_adbExecutablePath, ["version"], cancellationToken);
        EnsureSuccess(result, "ADB 버전을 확인하지 못했습니다.");
        return result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
               ?? "Android Debug Bridge";
    }

    public async Task<IReadOnlyList<AdbDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(_adbExecutablePath, ["devices", "-l"], cancellationToken);
        EnsureSuccess(result, "ADB 장치 목록을 읽지 못했습니다.");
        return ParseDevices(result.StandardOutput);
    }

    public async Task<AdbScanResult> ScanAsync(
        AdbDeviceInfo device,
        string destinationDirectory,
        IReadOnlyList<string> mediaRoots,
        IProgress<AdbBackupProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        var destinationRoot = GetDeviceDestinationDirectory(destinationDirectory, device);
        var parsed = await EnumerateMediaAsync(device, mediaRoots, progress, cancellationToken);
        var files = new List<AdbMediaFile>(parsed.Count);
        long existingBytes = 0;
        var existingFiles = 0;

        foreach (var item in parsed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destinationPath = GetDestinationPath(destinationRoot, item.RelativePath, item.Kind);
            var exists = File.Exists(destinationPath) && new FileInfo(destinationPath).Length == item.Size;
            if (exists)
            {
                existingFiles++;
                existingBytes += item.Size;
            }

            files.Add(item with { DestinationPath = destinationPath, IsAlreadyBackedUp = exists });
        }

        progress?.Report(new AdbBackupProgress(
            "scan-complete", files.Count, files.Count, files.Sum(file => file.Size), files.Sum(file => file.Size), null,
            $"ADB 검사 완료 · 전체 {files.Count:N0}개 · 새로 받을 파일 {files.Count - existingFiles:N0}개"));

        return new AdbScanResult(device, destinationRoot, files, existingFiles, existingBytes);
    }

    public async Task<IReadOnlyList<AdbMediaFile>> EnumerateMediaAsync(
        AdbDeviceInfo device,
        IReadOnlyList<string> mediaRoots,
        IProgress<AdbBackupProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!device.IsAuthorized)
        {
            throw new InvalidOperationException(
                "선택한 Android 기기가 ADB를 허용하지 않았습니다. 휴대폰 잠금을 풀고 USB 디버깅 허용 창에서 ‘허용’을 누르세요.");
        }

        var roots = NormalizeRoots(mediaRoots);
        if (roots.Count == 0)
        {
            throw new InvalidOperationException("검사할 Android 폴더를 하나 이상 선택해 주세요.");
        }

        progress?.Report(new AdbBackupProgress(
            "scan", 0, 0, 0, 0, null, "ADB로 DCIM·Pictures·Movies 목록을 읽는 중…"));

        var script = BuildListingScript(roots);
        var command = await _runner.RunAsync(
            _adbExecutablePath,
            ["-s", device.Serial, "exec-out", "sh", "-c", script],
            cancellationToken);
        if (command.ExitCode != 0)
        {
            // 일부 구형 제조사 toybox가 -exec ... +를 지원하지 않으면 호환 명령으로 한 번만 재시도합니다.
            command = await _runner.RunAsync(
                _adbExecutablePath,
                ["-s", device.Serial, "exec-out", "sh", "-c", BuildLegacyListingScript(roots)],
                cancellationToken);
        }
        EnsureSuccess(command, "Android 미디어 파일 목록을 읽지 못했습니다.");
        var parsed = ParseMediaListing(command.StandardOutput);
        progress?.Report(new AdbBackupProgress(
            "list-complete",
            parsed.Count,
            parsed.Count,
            parsed.Sum(file => file.Size),
            parsed.Sum(file => file.Size),
            null,
            $"ADB 목록 불러오기 완료 · {parsed.Count:N0}개"));
        return parsed;
    }

    public async Task<AdbBackupResult> BackupAsync(
        AdbScanResult scan,
        IProgress<AdbBackupProgress>? progress,
        CancellationToken cancellationToken,
        int retryCount = 2)
    {
        ArgumentNullException.ThrowIfNull(scan);
        var pending = scan.PendingFiles;
        var totalBytes = pending.Sum(file => file.Size);
        long completedBytes = 0;
        var completedFiles = 0;
        var skippedFiles = 0;

        try
        {
            foreach (var file in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(file.DestinationPath)!);

                if (File.Exists(file.DestinationPath) && new FileInfo(file.DestinationPath).Length == file.Size)
                {
                    skippedFiles++;
                    completedBytes += file.Size;
                    ReportTransferProgress(file, completedFiles + skippedFiles, pending.Count, completedBytes, totalBytes,
                        progress, "기존 완료 파일 건너뜀");
                    continue;
                }

                var partialPath = file.DestinationPath + ".partial";
                Exception? lastError = null;
                for (var attempt = 0; attempt <= retryCount; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if (File.Exists(partialPath))
                        {
                            File.Delete(partialPath);
                        }

                        var fileProgress = new Progress<long>(currentBytes =>
                            ReportTransferProgress(file, completedFiles + skippedFiles, pending.Count,
                                completedBytes + Math.Min(currentBytes, file.Size), totalBytes, progress,
                                $"ADB Pull 전송 중 · {file.Name}"));

                        var result = await _runner.PullAsync(
                            _adbExecutablePath,
                            ["-s", scan.Device.Serial, "pull", "-a", file.RemotePath, partialPath],
                            partialPath,
                            fileProgress,
                            cancellationToken);
                        EnsureSuccess(result, $"{file.Name} ADB Pull에 실패했습니다.");

                        var actualSize = File.Exists(partialPath) ? new FileInfo(partialPath).Length : -1;
                        if (actualSize != file.Size)
                        {
                            throw new IOException(
                                $"{file.Name} 크기 검증 실패: 기기 {file.Size:N0}바이트, PC {Math.Max(actualSize, 0):N0}바이트");
                        }

                        File.Move(partialPath, file.DestinationPath, overwrite: true);
                        if (file.ModifiedUtc is { } modifiedUtc)
                        {
                            File.SetLastWriteTimeUtc(file.DestinationPath, modifiedUtc.UtcDateTime);
                        }

                        completedFiles++;
                        completedBytes += file.Size;
                        ReportTransferProgress(file, completedFiles + skippedFiles, pending.Count, completedBytes, totalBytes,
                            progress, $"완료 · {file.Name}");
                        lastError = null;
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception exception) when (attempt < retryCount)
                    {
                        lastError = exception;
                        progress?.Report(new AdbBackupProgress(
                            "retry", completedFiles + skippedFiles, pending.Count, completedBytes, totalBytes, file.Name,
                            $"ADB 연결 재시도 {attempt + 1}/{retryCount} · {file.Name}"));
                        await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)), cancellationToken);
                    }
                    catch (Exception exception)
                    {
                        lastError = exception;
                    }
                }

                if (lastError is not null)
                {
                    throw new IOException($"{file.Name} 전송 실패: {lastError.Message}", lastError);
                }
            }

            return new AdbBackupResult(completedFiles, skippedFiles, completedBytes, scan.DestinationDirectory, false);
        }
        catch (OperationCanceledException)
        {
            return new AdbBackupResult(completedFiles, skippedFiles, completedBytes, scan.DestinationDirectory, true);
        }
    }

    public async Task DownloadFileAsync(
        AdbDeviceInfo device,
        string remotePath,
        string localPath,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        var result = await _runner.PullAsync(
            _adbExecutablePath,
            ["-s", device.Serial, "pull", remotePath, localPath],
            localPath,
            null,
            cancellationToken);
        EnsureSuccess(result, $"{Path.GetFileName(remotePath)} 파일을 가져오지 못했습니다.");
    }

    public async Task<OutboundTransferResult> PushFilesAsync(
        AdbDeviceInfo device,
        IReadOnlyList<string> localPaths,
        string remoteDirectory,
        OutboundConflictPolicy conflictPolicy,
        bool verifySha256,
        IProgress<OutboundTransferProgress>? progress,
        CancellationToken cancellationToken,
        int retryCount = 2)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!device.IsAuthorized)
        {
            throw new InvalidOperationException("Android 기기에서 USB 디버깅 RSA 허용이 필요합니다.");
        }

        if (!remoteDirectory.StartsWith("/sdcard/", StringComparison.Ordinal))
        {
            throw new ArgumentException("Android 공유 저장소(/sdcard) 아래 폴더만 사용할 수 있습니다.", nameof(remoteDirectory));
        }

        var files = localPaths
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => new FileInfo(path))
            .ToList();
        var mkdir = await _runner.RunAsync(
            _adbExecutablePath,
            ["-s", device.Serial, "shell", $"mkdir -p {QuoteRemoteShellArgument(remoteDirectory)}"],
            cancellationToken);
        EnsureSuccess(mkdir, "Android 대상 폴더를 만들지 못했습니다.");

        var totalBytes = files.Sum(file => file.Length);
        long processedBytes = 0;
        long copiedBytes = 0;
        var completed = 0;
        var skipped = 0;
        var failed = 0;

        try
        {
            foreach (var localFile in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var safeName = SanitizeRemoteFileName(localFile.Name);
                var remotePath = $"{remoteDirectory.TrimEnd('/')}/{safeName}";
                var remoteSize = await GetRemoteFileSizeAsync(device.Serial, remotePath, cancellationToken);
                if (conflictPolicy == OutboundConflictPolicy.SkipExactAndRename && remoteSize is not null)
                {
                    if (remoteSize.Value == localFile.Length)
                    {
                        skipped++;
                        processedBytes += localFile.Length;
                        Report(localFile.FullName, TransferStatus.Skipped, "같은 크기 파일 건너뜀");
                        continue;
                    }

                    remotePath = await GetUniqueRemotePathAsync(
                        device.Serial,
                        remoteDirectory,
                        safeName,
                        cancellationToken);
                }

                var partialPath = remotePath + ".partial";
                Exception? lastError = null;
                for (var attempt = 0; attempt <= retryCount; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var fileProgress = new Progress<double>(percent =>
                            Report(
                                localFile.FullName,
                                TransferStatus.Transferring,
                                $"Android로 전송 중 · {localFile.Name}",
                                (long)(localFile.Length * Math.Clamp(percent, 0, 100) / 100d)));
                        var pushed = await _runner.PushAsync(
                            _adbExecutablePath,
                            ["-s", device.Serial, "push", "-p", localFile.FullName, partialPath],
                            fileProgress,
                            cancellationToken);
                        EnsureSuccess(pushed, $"{localFile.Name} ADB Push에 실패했습니다.");

                        var pushedSize = await GetRemoteFileSizeAsync(device.Serial, partialPath, cancellationToken);
                        if (pushedSize != localFile.Length)
                        {
                            throw new IOException(
                                $"{localFile.Name} 크기 검증 실패: PC {localFile.Length:N0}바이트, Android {pushedSize.GetValueOrDefault():N0}바이트");
                        }

                        if (verifySha256)
                        {
                            var localHash = await ComputeSha256HexAsync(localFile.FullName, cancellationToken);
                            var remoteHash = await GetRemoteSha256Async(device.Serial, partialPath, cancellationToken);
                            if (!localHash.Equals(remoteHash, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new IOException($"{localFile.Name} SHA-256 검증에 실패했습니다.");
                            }
                        }

                        var moved = await _runner.RunAsync(
                            _adbExecutablePath,
                            ["-s", device.Serial, "shell",
                                $"mv -f {QuoteRemoteShellArgument(partialPath)} {QuoteRemoteShellArgument(remotePath)}"],
                            cancellationToken);
                        EnsureSuccess(moved, $"{localFile.Name} 완료 파일 이름 변경에 실패했습니다.");

                        completed++;
                        copiedBytes += localFile.Length;
                        processedBytes += localFile.Length;
                        Report(localFile.FullName, TransferStatus.Completed, $"완료 · {localFile.Name}");
                        _ = await _runner.RunAsync(
                            _adbExecutablePath,
                            ["-s", device.Serial, "shell",
                                $"am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d {QuoteRemoteShellArgument($"file://{remotePath}")}"],
                            cancellationToken);
                        lastError = null;
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception exception) when (attempt < retryCount)
                    {
                        lastError = exception;
                        Report(localFile.FullName, TransferStatus.Transferring,
                            $"연결 재시도 {attempt + 1}/{retryCount} · {localFile.Name}");
                        await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)), cancellationToken);
                    }
                    catch (Exception exception)
                    {
                        lastError = exception;
                    }
                }

                if (lastError is not null)
                {
                    failed++;
                    processedBytes += localFile.Length;
                    Report(localFile.FullName, TransferStatus.Failed, lastError.Message);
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
                remoteDirectory);
        }

        return new OutboundTransferResult(
            completed,
            skipped,
            failed,
            copiedBytes,
            false,
            remoteDirectory);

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

    public static IReadOnlyList<AdbDeviceInfo> ParseDevices(string output)
    {
        var devices = new List<AdbDeviceInfo>();
        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)
                                 || line.StartsWith('*'))
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var properties = parts.Skip(2)
                .Select(part => part.Split(':', 2))
                .Where(pair => pair.Length == 2)
                .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase);
            properties.TryGetValue("model", out var model);
            properties.TryGetValue("product", out var product);
            properties.TryGetValue("transport_id", out var transportId);
            var displayName = string.IsNullOrWhiteSpace(model)
                ? "Android"
                : model.Replace('_', ' ');
            devices.Add(new AdbDeviceInfo(parts[0], parts[1], displayName, product, transportId));
        }

        return devices;
    }

    public static IReadOnlyList<AdbMediaFile> ParseMediaListing(string output)
    {
        var files = new List<AdbMediaFile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = rawLine.Contains('\t')
                ? rawLine.Split('\t', 3)
                : rawLine.Split('|', 3);
            if (fields.Length != 3
                || !long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var size)
                || size < 0
                || !long.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds))
            {
                continue;
            }

            var remotePath = fields[2].Trim();
            if (!TryGetSafeRelativePath(remotePath, out var relativePath) || !seen.Add(remotePath))
            {
                continue;
            }

            DateTimeOffset? modifiedUtc = null;
            try
            {
                modifiedUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                // 일부 제조사 파일 시스템이 잘못된 날짜를 반환하면 날짜 없이 계속합니다.
            }

            var name = Path.GetFileName(relativePath.Replace('/', Path.DirectorySeparatorChar));
            files.Add(new AdbMediaFile(
                remotePath,
                relativePath,
                name,
                size,
                modifiedUtc,
                Classify(name),
                string.Empty,
                false));
        }

        return files.OrderBy(file => file.RemotePath, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string GetDeviceDestinationDirectory(string root, AdbDeviceInfo device)
    {
        var safeName = SanitizePathSegment(device.DisplayName);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(device.Serial)))[..8].ToLowerInvariant();
        return Path.Combine(root, "Android_ADB", $"{safeName}_{id}");
    }

    public static string GetDestinationPath(string deviceRoot, string relativePath, MediaKind kind)
    {
        var category = kind switch
        {
            MediaKind.Photo => "Photos",
            MediaKind.Video => "Videos",
            MediaKind.Sidecar => "Sidecars",
            _ => "Other"
        };
        return BackupPathResolver.GetDestinationPath(deviceRoot, $"{category}/{relativePath}");
    }

    private static IReadOnlyList<string> NormalizeRoots(IReadOnlyList<string> mediaRoots) => mediaRoots
        .Where(root => !string.IsNullOrWhiteSpace(root))
        .Select(root => root.Replace('\\', '/').TrimEnd('/'))
        .Where(root => root.StartsWith("/sdcard/", StringComparison.Ordinal) || root.Equals("/sdcard", StringComparison.Ordinal))
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    private static string BuildListingScript(IReadOnlyList<string> roots)
    {
        var safeRoots = string.Join(' ', roots.Select(root => $"'{root.Replace("'", "'\\''")}'"));
        return $"for p in {safeRoots}; do if [ -d \"$p\" ]; then " +
               "toybox find \"$p\" -type f -exec toybox stat -c '%s|%Y|%n' '{}' +; " +
               "fi; done";
    }

    private static string BuildLegacyListingScript(IReadOnlyList<string> roots)
    {
        var safeRoots = string.Join(' ', roots.Select(root => $"'{root.Replace("'", "'\\''")}'"));
        return $"for p in {safeRoots}; do if [ -d \"$p\" ]; then " +
               "toybox find \"$p\" -type f -exec toybox stat -c '%s|%Y|%n' '{}' ';'; " +
               "fi; done";
    }

    private static bool TryGetSafeRelativePath(string remotePath, out string relativePath)
    {
        const string sdcardPrefix = "/sdcard/";
        const string storagePrefix = "/storage/emulated/0/";
        if (remotePath.StartsWith(sdcardPrefix, StringComparison.Ordinal))
        {
            relativePath = remotePath[sdcardPrefix.Length..];
        }
        else if (remotePath.StartsWith(storagePrefix, StringComparison.Ordinal))
        {
            relativePath = remotePath[storagePrefix.Length..];
        }
        else
        {
            relativePath = string.Empty;
            return false;
        }

        var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length > 1 && segments.All(segment => segment is not "." and not "..");
    }

    private static MediaKind Classify(string name)
    {
        var extension = Path.GetExtension(name);
        if (PhotoExtensions.Contains(extension))
        {
            return MediaKind.Photo;
        }
        if (VideoExtensions.Contains(extension))
        {
            return MediaKind.Video;
        }
        return SidecarExtensions.Contains(extension) ? MediaKind.Sidecar : MediaKind.Other;
    }

    private async Task<long?> GetRemoteFileSizeAsync(
        string serial,
        string remotePath,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            _adbExecutablePath,
            ["-s", serial, "shell", $"toybox stat -c %s {QuoteRemoteShellArgument(remotePath)}"],
            cancellationToken);
        if (result.ExitCode != 0)
        {
            return null;
        }

        return long.TryParse(
            result.StandardOutput.Trim(),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var size)
            ? size
            : null;
    }

    private async Task<string> GetUniqueRemotePathAsync(
        string serial,
        string remoteDirectory,
        string fileName,
        CancellationToken cancellationToken)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var index = 1; index < 100_000; index++)
        {
            var candidate = $"{remoteDirectory.TrimEnd('/')}/{stem} ({index}){extension}";
            if (await GetRemoteFileSizeAsync(serial, candidate, cancellationToken) is null)
            {
                return candidate;
            }
        }

        throw new IOException($"{fileName}의 사용 가능한 Android 파일명을 만들지 못했습니다.");
    }

    private async Task<string> GetRemoteSha256Async(
        string serial,
        string remotePath,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            _adbExecutablePath,
            ["-s", serial, "shell", $"toybox sha256sum {QuoteRemoteShellArgument(remotePath)}"],
            cancellationToken);
        EnsureSuccess(result, "Android SHA-256 계산에 실패했습니다.");
        return result.StandardOutput.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
               ?? throw new IOException("Android가 SHA-256 결과를 반환하지 않았습니다.");
    }

    private static async Task<string> ComputeSha256HexAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    private static string SanitizeRemoteFileName(string fileName)
    {
        var sanitized = new string(fileName
            .Select(character => character is '/' or '\\' || char.IsControl(character) ? '_' : character)
            .ToArray())
            .Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "PC-File" : sanitized;
    }

    private static string QuoteRemoteShellArgument(string value) =>
        "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";

    private static string SanitizePathSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var result = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray())
            .Trim(' ', '.');
        return string.IsNullOrWhiteSpace(result) ? "Android" : result;
    }

    private static void ReportTransferProgress(
        AdbMediaFile file,
        int processedFiles,
        int totalFiles,
        long processedBytes,
        long totalBytes,
        IProgress<AdbBackupProgress>? progress,
        string message) =>
        progress?.Report(new AdbBackupProgress(
            "transfer", processedFiles, totalFiles, processedBytes, totalBytes, file.Name, message));

    private static void EnsureSuccess(AdbCommandResult result, string message)
    {
        if (result.ExitCode == 0)
        {
            return;
        }

        var detail = string.IsNullOrWhiteSpace(result.StandardError)
            ? result.StandardOutput.Trim()
            : result.StandardError.Trim();
        throw new IOException(string.IsNullOrWhiteSpace(detail) ? message : $"{message} {detail}");
    }
}

internal sealed class AdbProcessRunner : IAdbCommandRunner
{
    public Task<AdbCommandResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        RunProcessAsync(executablePath, arguments, null, null, cancellationToken);

    public Task<AdbCommandResult> PullAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        string partialPath,
        IProgress<long>? progress,
        CancellationToken cancellationToken) =>
        RunProcessAsync(executablePath, arguments, partialPath, progress, cancellationToken);

    public Task<AdbCommandResult> PushAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        IProgress<double>? progress,
        CancellationToken cancellationToken) =>
        RunPushProcessAsync(executablePath, arguments, progress, cancellationToken);

    private static async Task<AdbCommandResult> RunProcessAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        string? partialPath,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new IOException("ADB 프로세스를 시작하지 못했습니다.");
            }

            var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
            var exitTask = process.WaitForExitAsync(cancellationToken);
            while (!exitTask.IsCompleted)
            {
                await Task.WhenAny(exitTask, Task.Delay(200, cancellationToken));
                if (partialPath is not null && progress is not null && File.Exists(partialPath))
                {
                    progress.Report(new FileInfo(partialPath).Length);
                }
            }

            await exitTask;
            if (partialPath is not null && progress is not null && File.Exists(partialPath))
            {
                progress.Report(new FileInfo(partialPath).Length);
            }
            return new AdbCommandResult(process.ExitCode, await standardOutput, await standardError);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private static async Task<AdbCommandResult> RunPushProcessAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new IOException("ADB Push 프로세스를 시작하지 못했습니다.");
            }

            var standardOutput = ReadProgressOutputAsync(process.StandardOutput, progress, cancellationToken);
            var standardError = ReadProgressOutputAsync(process.StandardError, progress, cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var output = await standardOutput;
            var error = await standardError;
            if (process.ExitCode == 0)
            {
                progress?.Report(100);
            }
            return new AdbCommandResult(process.ExitCode, output, error);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
    }

    private static async Task<string> ReadProgressOutputAsync(
        StreamReader reader,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var buffer = new char[1024];
        var tail = string.Empty;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                break;
            }

            var chunk = new string(buffer, 0, read);
            output.Append(chunk);
            var scanText = tail + chunk;
            foreach (Match match in Regex.Matches(scanText, @"(?<!\d)(\d{1,3})%"))
            {
                if (double.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var percent))
                {
                    progress?.Report(Math.Clamp(percent, 0, 100));
                }
            }
            tail = scanText.Length > 16 ? scanText[^16..] : scanText;
        }
        return output.ToString();
    }
}
