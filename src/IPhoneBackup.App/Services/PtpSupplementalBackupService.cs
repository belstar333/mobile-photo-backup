using System.IO;
using System.Security.Cryptography;
using IPhoneBackup.Core.Models;
using IPhoneBackup.Core.Services;
using Windows.Media.Import;
using Windows.Storage;

namespace IPhoneBackup.App.Services;

public sealed record PtpSupplementalProgress(
    string Stage,
    int ProcessedItems,
    int TotalItems,
    long ProcessedBytes,
    long TotalBytes,
    double Percent,
    string Message);

public sealed record PtpSupplementalSummary(
    string SourceName,
    int TotalFiles,
    long TotalBytes,
    int CoveredGroups,
    int PartialGroups,
    int MissingGroups,
    int SelectedFiles,
    long SelectedBytes)
{
    public int SelectedGroups => PartialGroups + MissingGroups;
}

public sealed record PtpSupplementalImportResult(
    int ImportedFiles,
    long ImportedBytes,
    int RemovedExactDuplicates,
    int SavedFiles,
    string DestinationDirectory);

public sealed record PtpBackupDevice(
    string Id,
    string DisplayName,
    string Description,
    string Manufacturer)
{
    public override string ToString() => DisplayName;
}

public sealed record PtpMediaFile(
    string ItemKey,
    string Name,
    long Size,
    DateTimeOffset? ModifiedUtc,
    MediaKind Kind);

public sealed class PtpSupplementalBackupService
{
    public async Task<IReadOnlyList<PtpBackupDevice>> GetAppleDevicesAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await PhotoImportManager.IsSupportedAsync())
        {
            return [];
        }

        var sources = await PhotoImportManager.FindAllSourcesAsync();
        cancellationToken.ThrowIfCancellationRequested();
        return sources
            .Where(IsAppleSource)
            .Select(source => new PtpBackupDevice(
                source.Id,
                source.DisplayName,
                GetSafely(() => source.Description) ?? "Apple 사진 가져오기 장치",
                GetSafely(() => source.Manufacturer) ?? "Apple"))
            .OrderBy(device => device.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<PtpBackupDevice>> GetAndroidDevicesAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await PhotoImportManager.IsSupportedAsync())
        {
            return [];
        }

        var sources = await PhotoImportManager.FindAllSourcesAsync();
        cancellationToken.ThrowIfCancellationRequested();
        return sources
            .Where(IsAndroidSource)
            .Select(source => new PtpBackupDevice(
                source.Id,
                source.DisplayName,
                GetSafely(() => source.Description) ?? "Android MTP 장치",
                GetSafely(() => source.Manufacturer) ?? "Android"))
            .OrderBy(device => device.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<PtpMediaFile>> EnumerateAndroidMediaAsync(
        PtpBackupDevice device,
        bool cameraRollOnly,
        IProgress<PtpSupplementalProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        var source = await PhotoImportSource.FromIdAsync(device.Id);
        cancellationToken.ThrowIfCancellationRequested();
        if (source is null || !IsAndroidSource(source))
        {
            throw new InvalidOperationException(
                "선택한 Android 장치가 더 이상 연결되어 있지 않습니다. 장치 목록을 새로고침해 주세요.");
        }

        if (source.IsLocked == true)
        {
            throw new InvalidOperationException("Android 장치가 잠겨 있습니다. 잠금을 푼 뒤 다시 시도해 주세요.");
        }

        using var session = source.CreateImportSession();
        var findProgress = new Progress<uint>(count => progress?.Report(new PtpSupplementalProgress(
            "scan", checked((int)count), 0, 0, 0, 0,
            $"MTP 사진·영상 목록 읽는 중 · {count:N0}개")));
        var findResult = await session.FindItemsAsync(
                GetAndroidContentFilter(cameraRollOnly),
                PhotoImportItemSelectionMode.SelectNone)
            .AsTask(cancellationToken, findProgress);
        if (!findResult.HasSucceeded)
        {
            throw new IOException("Windows 사진 가져오기에서 Android 미디어 목록을 읽지 못했습니다.");
        }

        var files = findResult.FoundItems
            .SelectMany(CreateMediaFiles)
            .OrderBy(file => file.ModifiedUtc)
            .ThenBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        progress?.Report(new PtpSupplementalProgress(
            "ready", files.Count, files.Count, files.Sum(file => file.Size), files.Sum(file => file.Size), 100,
            $"MTP 목록 불러오기 완료 · {files.Count:N0}개"));
        return files;
    }

    public async Task<PtpSupplementalSession> ScanAsync(
        string preferredDeviceId,
        string preferredDeviceName,
        string destinationDirectory,
        BackupFolderLayout folderLayout,
        IReadOnlyList<MediaItem> afcItems,
        IProgress<PtpSupplementalProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        progress?.Report(new PtpSupplementalProgress(
            "source", 0, 0, 0, 0, 0, "Windows 사진 가져오기 장치를 찾는 중…"));

        if (!await PhotoImportManager.IsSupportedAsync())
        {
            throw new NotSupportedException("이 Windows 환경에서는 사진 가져오기(PTP)를 지원하지 않습니다.");
        }

        var sources = await PhotoImportManager.FindAllSourcesAsync();
        var source = SelectSource(sources, preferredDeviceId, preferredDeviceName);
        var supplementalRoot = Path.Combine(destinationDirectory, "PTP_Extra");
        var localFiles = BuildLocalFingerprintIndex(
            destinationDirectory,
            supplementalRoot,
            folderLayout,
            afcItems);
        return await ScanSourceAsync(
            source,
            supplementalRoot,
            localFiles,
            null,
            PhotoImportContentTypeFilter.ImagesAndVideos,
            progress,
            cancellationToken);
    }

    public async Task<PtpSupplementalSession> ScanAndroidAsync(
        PtpBackupDevice device,
        string destinationDirectory,
        IReadOnlySet<string>? selectedItemKeys,
        bool cameraRollOnly,
        IProgress<PtpSupplementalProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        progress?.Report(new PtpSupplementalProgress(
            "source", 0, 0, 0, 0, 0, "Android MTP 장치에 연결하는 중…"));
        if (!await PhotoImportManager.IsSupportedAsync())
        {
            throw new NotSupportedException("이 Windows 환경에서는 MTP 사진 가져오기를 지원하지 않습니다.");
        }

        var source = await PhotoImportSource.FromIdAsync(device.Id);
        cancellationToken.ThrowIfCancellationRequested();
        if (source is null || !IsAndroidSource(source))
        {
            throw new InvalidOperationException(
                "선택한 Android 장치가 더 이상 연결되어 있지 않습니다. 장치 목록을 새로고침해 주세요.");
        }

        var displayName = string.IsNullOrWhiteSpace(source.DisplayName) ? device.DisplayName : source.DisplayName;
        var idHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(device.Id)))
            .ToLowerInvariant()[..8];
        var deviceDirectoryName = $"{SanitizeDirectoryName(displayName)}_{idHash}";
        var androidRoot = Path.Combine(destinationDirectory, "Android_MTP", deviceDirectoryName);
        var localFiles = BuildLocalFingerprintIndex(
            destinationDirectory,
            androidRoot,
            BackupFolderLayout.PreserveDcim,
            []);
        return await ScanSourceAsync(
            source,
            androidRoot,
            localFiles,
            selectedItemKeys,
            GetAndroidContentFilter(cameraRollOnly),
            progress,
            cancellationToken);
    }

    private static async Task<PtpSupplementalSession> ScanSourceAsync(
        PhotoImportSource source,
        string supplementalRoot,
        Dictionary<FileKey, List<LocalFingerprint>> localFiles,
        IReadOnlySet<string>? selectedItemKeys,
        PhotoImportContentTypeFilter contentTypeFilter,
        IProgress<PtpSupplementalProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (source.IsLocked == true)
        {
            throw new InvalidOperationException("모바일 기기가 잠겨 있습니다. 잠금을 푼 뒤 다시 시도해 주세요.");
        }

        var stagingDirectory = Path.Combine(
            supplementalRoot,
            ".staging",
            DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stagingDirectory);
        var storageFolder = await StorageFolder.GetFolderFromPathAsync(stagingDirectory);

        var session = source.CreateImportSession();
        session.DestinationFolder = storageFolder;
        session.AppendSessionDateToDestinationFolder = false;
        session.SubfolderCreationMode = PhotoImportSubfolderCreationMode.DoNotCreateSubfolders;

        try
        {
            var findProgress = new Progress<uint>(count => progress?.Report(new PtpSupplementalProgress(
                "scan",
                checked((int)count),
                0,
                0,
                0,
                0,
                $"PTP 사진·영상 목록 읽는 중 · {count:N0}개")));
            var findResult = await session.FindItemsAsync(
                    contentTypeFilter,
                    PhotoImportItemSelectionMode.SelectNone)
                .AsTask(cancellationToken, findProgress);
            if (!findResult.HasSucceeded)
            {
                throw new IOException("Windows 사진 가져오기에서 미디어 목록을 읽지 못했습니다.");
            }

            findResult.SetImportMode(PhotoImportImportMode.ImportEverything);
            var groups = findResult.FoundItems.Select(CreateGroup).ToList();
            var matches = SupplementalBackupMatcher.Match(
                groups.Select(group => group.FingerprintGroup).ToList(),
                localFiles.Values.SelectMany(paths => paths.Select(path => path.Fingerprint)).ToList());

            var coveredGroups = 0;
            var partialGroups = 0;
            var missingGroups = 0;
            for (var index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                var match = matches[index];
                var selectedByUser = selectedItemKeys is null
                                     || selectedItemKeys.Contains(group.FingerprintGroup.Key);
                group.Item.IsSelected = match.NeedsImport && selectedByUser;
                switch (match.Status)
                {
                    case SupplementalMatchStatus.Covered:
                        coveredGroups++;
                        break;
                    case SupplementalMatchStatus.Partial:
                        partialGroups++;
                        break;
                    default:
                        missingGroups++;
                        break;
                }
            }

            var summary = new PtpSupplementalSummary(
                source.DisplayName,
                checked((int)findResult.TotalCount),
                checked((long)findResult.TotalSizeInBytes),
                coveredGroups,
                partialGroups,
                missingGroups,
                checked((int)findResult.SelectedTotalCount),
                checked((long)findResult.SelectedTotalSizeInBytes));
            progress?.Report(new PtpSupplementalProgress(
                "ready", 0, summary.SelectedFiles, 0, summary.SelectedBytes, 0,
                $"PTP 보충 대상 {summary.SelectedFiles:N0}개를 찾았습니다."));

            return new PtpSupplementalSession(
                session,
                findResult,
                summary,
                supplementalRoot,
                stagingDirectory,
                localFiles,
                progress);
        }
        catch
        {
            session.Dispose();
            PreserveInterruptedDirectory(stagingDirectory, supplementalRoot);
            throw;
        }
    }

    private static bool IsAndroidSource(PhotoImportSource source)
    {
        if (IsAppleSource(source) || source.IsMassStorage == true)
        {
            return false;
        }

        if (source.Type is not (PhotoImportSourceType.Phone
            or PhotoImportSourceType.MediaPlayer
            or PhotoImportSourceType.Generic))
        {
            return false;
        }

        var name = source.DisplayName;
        return !string.IsNullOrWhiteSpace(name)
               && !name.EndsWith(":\\", StringComparison.OrdinalIgnoreCase)
               && !name.Contains("UEFI", StringComparison.OrdinalIgnoreCase);
    }

    private static PhotoImportContentTypeFilter GetAndroidContentFilter(bool cameraRollOnly) => cameraRollOnly
        ? PhotoImportContentTypeFilter.ImagesAndVideosFromCameraRoll
        : PhotoImportContentTypeFilter.ImagesAndVideos;

    private static bool IsAppleSource(PhotoImportSource source) =>
        GetSafely(() => source.Manufacturer)?.Contains("Apple", StringComparison.OrdinalIgnoreCase) == true
        || source.DisplayName.Contains("iPhone", StringComparison.OrdinalIgnoreCase)
        || source.DisplayName.Contains("iPad", StringComparison.OrdinalIgnoreCase);

    private static PhotoImportSource SelectSource(
        IReadOnlyList<PhotoImportSource> sources,
        string preferredDeviceId,
        string preferredDeviceName)
    {
        if (sources.Count == 0)
        {
            throw new InvalidOperationException(
                "Windows 사진 가져오기에서 연결된 장치를 찾지 못했습니다. iPhone/iPad 잠금과 신뢰 상태를 확인해 주세요.");
        }

        static bool EqualsText(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left)
            && !string.IsNullOrWhiteSpace(right)
            && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        var exact = sources.FirstOrDefault(source =>
            EqualsText(GetSafely(() => source.SerialNumber), preferredDeviceId)
            || EqualsText(source.DisplayName, preferredDeviceName));
        if (exact is not null)
        {
            return exact;
        }

        var appleSources = sources.Where(IsAppleSource)
            .ToList();
        if (appleSources.Count == 1)
        {
            return appleSources[0];
        }

        var names = string.Join(", ", sources.Select(source => source.DisplayName));
        throw new InvalidOperationException(
            $"PTP 장치를 하나로 결정할 수 없습니다. 다른 카메라·휴대폰을 분리하고 다시 시도해 주세요. 발견: {names}");
    }

    private static string? GetSafely(Func<string> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return null;
        }
    }

    private static string SanitizeDirectoryName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var result = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray())
            .Trim()
            .TrimEnd('.');
        return string.IsNullOrWhiteSpace(result) ? "Android" : result;
    }

    private static PtpGroup CreateGroup(PhotoImportItem item)
    {
        var files = new List<SupplementalFileFingerprint>
        {
            new(item.Name, checked((long)item.SizeInBytes), item.Date)
        };
        if (item.Sibling is { } sibling)
        {
            files.Add(new SupplementalFileFingerprint(
                sibling.Name,
                checked((long)sibling.SizeInBytes),
                sibling.Date));
        }

        files.AddRange(item.Sidecars.Select(sidecar => new SupplementalFileFingerprint(
            sidecar.Name,
            checked((long)sidecar.SizeInBytes),
            sidecar.Date)));
        return new PtpGroup(
            item,
            new SupplementalMediaGroup(item.ItemKey.ToString(), files));
    }

    private static IEnumerable<PtpMediaFile> CreateMediaFiles(PhotoImportItem item)
    {
        var itemKey = item.ItemKey.ToString();
        yield return new PtpMediaFile(
            itemKey,
            item.Name,
            checked((long)item.SizeInBytes),
            item.Date,
            ClassifyMedia(item.Name));

        if (item.Sibling is { } sibling)
        {
            yield return new PtpMediaFile(
                itemKey,
                sibling.Name,
                checked((long)sibling.SizeInBytes),
                sibling.Date,
                ClassifyMedia(sibling.Name));
        }

        foreach (var sidecar in item.Sidecars)
        {
            yield return new PtpMediaFile(
                itemKey,
                sidecar.Name,
                checked((long)sidecar.SizeInBytes),
                sidecar.Date,
                MediaKind.Sidecar);
        }
    }

    private static MediaKind ClassifyMedia(string name)
    {
        var extension = Path.GetExtension(name);
        if (extension.Equals(".xmp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".aae", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return MediaKind.Sidecar;
        }

        if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mov", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".m4v", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".3gp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".webm", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".avi", StringComparison.OrdinalIgnoreCase))
        {
            return MediaKind.Video;
        }

        return MediaKind.Photo;
    }

    private static Dictionary<FileKey, List<LocalFingerprint>> BuildLocalFingerprintIndex(
        string destinationDirectory,
        string supplementalRoot,
        BackupFolderLayout folderLayout,
        IEnumerable<MediaItem> afcItems)
    {
        var result = new Dictionary<FileKey, List<LocalFingerprint>>();
        foreach (var item in afcItems)
        {
            var path = BackupPathResolver.GetDestinationPath(destinationDirectory, item, folderLayout);
            if (!File.Exists(path) || new FileInfo(path).Length != item.Size)
            {
                continue;
            }

            AddLocal(result, path, new SupplementalFileFingerprint(item.Name, item.Size, item.ModifiedUtc));
        }

        if (Directory.Exists(supplementalRoot))
        {
            foreach (var path in Directory.EnumerateFiles(supplementalRoot, "*", SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}.staging{Path.DirectorySeparatorChar}",
                        StringComparison.OrdinalIgnoreCase)
                    || path.Contains($"{Path.DirectorySeparatorChar}Interrupted{Path.DirectorySeparatorChar}",
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var info = new FileInfo(path);
                AddLocal(result, path, new SupplementalFileFingerprint(
                    info.Name,
                    info.Length,
                    null));
            }
        }

        return result;
    }

    private static void AddLocal(
        Dictionary<FileKey, List<LocalFingerprint>> index,
        string path,
        SupplementalFileFingerprint fingerprint)
    {
        var key = FileKey.From(fingerprint.Name, fingerprint.Size);
        if (!index.TryGetValue(key, out var files))
        {
            files = [];
            index[key] = files;
        }

        files.Add(new LocalFingerprint(path, fingerprint));
    }

    internal static void PreserveInterruptedDirectory(string stagingDirectory, string supplementalRoot)
    {
        if (!Directory.Exists(stagingDirectory))
        {
            return;
        }

        if (!Directory.EnumerateFileSystemEntries(stagingDirectory).Any())
        {
            Directory.Delete(stagingDirectory);
            return;
        }

        var interruptedRoot = Path.Combine(supplementalRoot, "Interrupted");
        Directory.CreateDirectory(interruptedRoot);
        var destination = Path.Combine(interruptedRoot, Path.GetFileName(stagingDirectory));
        if (!Directory.Exists(destination))
        {
            Directory.Move(stagingDirectory, destination);
        }
    }

    internal readonly record struct FileKey(string Name, long Size)
    {
        public static FileKey From(string name, long size) =>
            new(name.Trim().ToUpperInvariant(), Math.Max(0, size));
    }

    internal sealed record LocalFingerprint(string Path, SupplementalFileFingerprint Fingerprint);
    private sealed record PtpGroup(PhotoImportItem Item, SupplementalMediaGroup FingerprintGroup);
}

public sealed class PtpSupplementalSession : IDisposable
{
    private readonly PhotoImportSession _session;
    private readonly PhotoImportFindItemsResult _findResult;
    private readonly string _supplementalRoot;
    private readonly string _stagingDirectory;
    private readonly Dictionary<PtpSupplementalBackupService.FileKey,
        List<PtpSupplementalBackupService.LocalFingerprint>> _localFiles;
    private readonly IProgress<PtpSupplementalProgress>? _progress;
    private bool _completed;
    private bool _disposed;

    internal PtpSupplementalSession(
        PhotoImportSession session,
        PhotoImportFindItemsResult findResult,
        PtpSupplementalSummary summary,
        string supplementalRoot,
        string stagingDirectory,
        Dictionary<PtpSupplementalBackupService.FileKey,
            List<PtpSupplementalBackupService.LocalFingerprint>> localFiles,
        IProgress<PtpSupplementalProgress>? progress)
    {
        _session = session;
        _findResult = findResult;
        Summary = summary;
        _supplementalRoot = supplementalRoot;
        _stagingDirectory = stagingDirectory;
        _localFiles = localFiles;
        _progress = progress;
    }

    public PtpSupplementalSummary Summary { get; }

    public async Task<PtpSupplementalImportResult> ImportAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Summary.SelectedFiles == 0)
        {
            _completed = true;
            CleanupEmptyStaging();
            return new PtpSupplementalImportResult(0, 0, 0, 0, _supplementalRoot);
        }

        var importProgress = new Progress<PhotoImportProgress>(value =>
        {
            var percent = Math.Clamp(value.ImportProgress * 100d, 0, 100);
            _progress?.Report(new PtpSupplementalProgress(
                "import",
                checked((int)value.ItemsImported),
                checked((int)value.TotalItemsToImport),
                checked((long)value.BytesImported),
                checked((long)value.TotalBytesToImport),
                percent,
                $"PTP 보충 전송 중 · {value.ItemsImported:N0}/{value.TotalItemsToImport:N0}"));
        });

        try
        {
            var result = await _findResult.ImportItemsAsync().AsTask(cancellationToken, importProgress);
            if (!result.HasSucceeded)
            {
                throw new IOException("PTP 보충 전송이 완료되지 않았습니다.");
            }

            var organized = await OrganizeImportedFilesAsync(cancellationToken);
            _completed = true;
            CleanupEmptyStaging();
            return new PtpSupplementalImportResult(
                checked((int)result.TotalCount),
                checked((long)result.TotalSizeInBytes),
                organized.RemovedDuplicates,
                organized.SavedFiles,
                _supplementalRoot);
        }
        catch
        {
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.Dispose();
        if (!_completed)
        {
            PtpSupplementalBackupService.PreserveInterruptedDirectory(_stagingDirectory, _supplementalRoot);
        }
    }

    private async Task<(int SavedFiles, int RemovedDuplicates)> OrganizeImportedFilesAsync(
        CancellationToken cancellationToken)
    {
        var saved = 0;
        var duplicates = 0;
        foreach (var sourcePath in Directory.EnumerateFiles(_stagingDirectory, "*", SearchOption.AllDirectories).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceInfo = new FileInfo(sourcePath);
            var key = PtpSupplementalBackupService.FileKey.From(sourceInfo.Name, sourceInfo.Length);
            if (_localFiles.TryGetValue(key, out var localCandidates)
                && await IsExactDuplicateAsync(sourcePath, localCandidates, cancellationToken))
            {
                File.Delete(sourcePath);
                duplicates++;
                continue;
            }

            var category = GetCategory(sourceInfo.Extension);
            var month = sourceInfo.LastWriteTime.Year is >= 2000 and <= 2100
                ? sourceInfo.LastWriteTime.ToString("yyyy-MM")
                : "Unknown-Date";
            var targetDirectory = Path.Combine(_supplementalRoot, category, month);
            Directory.CreateDirectory(targetDirectory);
            var targetPath = GetUniquePath(targetDirectory, sourceInfo.Name);
            File.Move(sourcePath, targetPath);
            AddImportedLocal(targetPath);
            saved++;
        }

        return (saved, duplicates);
    }

    private static async Task<bool> IsExactDuplicateAsync(
        string importedPath,
        IEnumerable<PtpSupplementalBackupService.LocalFingerprint> localCandidates,
        CancellationToken cancellationToken)
    {
        var importedHash = await ComputeSha256Async(importedPath, cancellationToken);
        foreach (var candidate in localCandidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(candidate.Path))
            {
                continue;
            }

            var candidateHash = await ComputeSha256Async(candidate.Path, cancellationToken);
            if (CryptographicOperations.FixedTimeEquals(importedHash, candidateHash))
            {
                return true;
            }
        }

        return false;
    }

    private void AddImportedLocal(string path)
    {
        var info = new FileInfo(path);
        var fingerprint = new SupplementalFileFingerprint(info.Name, info.Length, null);
        var key = PtpSupplementalBackupService.FileKey.From(info.Name, info.Length);
        if (!_localFiles.TryGetValue(key, out var files))
        {
            files = [];
            _localFiles[key] = files;
        }

        files.Add(new PtpSupplementalBackupService.LocalFingerprint(path, fingerprint));
    }

    private void CleanupEmptyStaging()
    {
        if (!Directory.Exists(_stagingDirectory))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(_stagingDirectory, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }

        if (!Directory.EnumerateFileSystemEntries(_stagingDirectory).Any())
        {
            Directory.Delete(_stagingDirectory);
        }
    }

    private static string GetCategory(string extension) => extension.ToUpperInvariant() switch
    {
        ".HEIC" or ".HEIF" or ".JPG" or ".JPEG" or ".PNG" or ".DNG" or ".GIF" or ".TIF" or ".TIFF"
            or ".WEBP" or ".BMP" or ".AVIF" => "Photos",
        ".MOV" or ".MP4" or ".M4V" or ".AVI" or ".3GP" or ".MTS" or ".M2TS" => "Videos",
        ".AAE" or ".XMP" or ".THM" => "Sidecars",
        _ => "Other"
    };

    private static string GetUniquePath(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            return path;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var index = 2; ; index++)
        {
            path = Path.Combine(directory, $"{stem}__PTP_{index}{extension}");
            if (!File.Exists(path))
            {
                return path;
            }
        }
    }

    private static async Task<byte[]> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await SHA256.HashDataAsync(stream, cancellationToken);
    }
}
