using IPhoneBackup.Core.Models;
using IPhoneBackup.Core.Services;
using System.Text;

var tests = new (string Name, Func<Task> Run)[]
{
    ("partial 파일 이어받기", ResumePartialFileAsync),
    ("같은 크기 완료 파일 건너뛰기", SkipExactExistingAsync),
    ("연결 오류 재시도", RetryAfterDisconnectAsync),
    ("잘린 저널 레코드 복구", IgnoreTruncatedJournalTailAsync),
    ("신규·정상·누락·변경 증분 분석", AnalyzeBackupNeedsAsync),
    ("정밀 검사 해시 불일치 탐지", DetectHashMismatchAsync),
    ("해시 불일치 파일 강제 재백업", RecopyHashMismatchAsync),
    ("기기별 백업 경로·스캔 기록 기억", RememberDeviceBackupPathAsync),
    ("ADB·MTP 미디어 목록 캐시", PersistMediaCatalogAsync),
    ("PC 파일 휴대폰 동기화 폴더 전송", ExportPcFilesToSyncFolderAsync),
    ("사진·영상 분리 경로", ResolveSeparatedMediaPathsAsync),
    ("PTP 보충 백업 중복 묶음 판정", MatchSupplementalGroupsAsync),
    ("ADB 장치 상태 해석", ParseAdbDevicesAsync),
    ("ADB Pull 증분 백업", AdbIncrementalBackupAsync),
    ("ADB Push 안전 전송", AdbPushTransferAsync)
};

var failures = new List<string>();
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS  {test.Name}");
    }
    catch (Exception exception)
    {
        failures.Add($"{test.Name}: {exception.Message}");
        Console.WriteLine($"FAIL  {test.Name} — {exception.Message}");
    }
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"{failures.Count}개 테스트 실패");
    return 1;
}

Console.WriteLine($"전체 {tests.Length}개 테스트 통과");
return 0;

static async Task ResumePartialFileAsync()
{
    using var temp = new TemporaryDirectory();
    var data = Enumerable.Range(0, 64).Select(value => (byte)value).ToArray();
    var item = CreateItem(data.Length);
    var destination = Path.Combine(temp.Path, "DCIM", "100APPLE", item.Name);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    await File.WriteAllBytesAsync(destination + ".partial", data[..17]);

    await using var source = new FakeSource(data);
    var engine = new BackupEngine(source);
    var result = await engine.RunAsync([item], new BackupOptions(temp.Path, RetryCount: 0), null, CancellationToken.None);

    Assert(result.CompletedFiles == 1, "완료 파일 수가 1이 아닙니다.");
    Assert(source.RequestedOffsets.SequenceEqual([17L]), "17바이트 위치에서 이어받지 않았습니다.");
    Assert(File.ReadAllBytes(destination).SequenceEqual(data), "이어받은 파일 내용이 원본과 다릅니다.");
    Assert(!File.Exists(destination + ".partial"), ".partial 파일이 완료 후 남았습니다.");
}

static async Task SkipExactExistingAsync()
{
    using var temp = new TemporaryDirectory();
    var data = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
    var item = CreateItem(data.Length);
    var destination = Path.Combine(temp.Path, "DCIM", "100APPLE", item.Name);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    await File.WriteAllBytesAsync(destination, data);

    await using var source = new FakeSource(data);
    var engine = new BackupEngine(source);
    var result = await engine.RunAsync([item], new BackupOptions(temp.Path), null, CancellationToken.None);

    Assert(result.SkippedFiles == 1, "기존 파일을 건너뛰지 않았습니다.");
    Assert(source.RequestedOffsets.Count == 0, "건너뛴 파일을 장치에서 읽었습니다.");
    Assert(item.Status == TransferStatus.Skipped, "항목 상태가 건너뜀이 아닙니다.");
}

static async Task RetryAfterDisconnectAsync()
{
    using var temp = new TemporaryDirectory();
    var data = Enumerable.Range(0, 128).Select(value => (byte)value).ToArray();
    var item = CreateItem(data.Length);
    await using var source = new FakeSource(data) { FailFirstDownload = true };
    var engine = new BackupEngine(source);
    var options = new BackupOptions(temp.Path, RetryCount: 2, InitialRetryDelay: TimeSpan.FromMilliseconds(1));
    var result = await engine.RunAsync([item], options, null, CancellationToken.None);

    Assert(result.CompletedFiles == 1, "재시도 후 완료되지 않았습니다.");
    Assert(source.ReconnectCount == 1, "연결 복구 횟수가 1이 아닙니다.");
    Assert(source.RequestedOffsets.Count == 2, "다운로드를 정확히 두 번 시도하지 않았습니다.");
}

static async Task IgnoreTruncatedJournalTailAsync()
{
    using var temp = new TemporaryDirectory();
    var journal = new BackupJournal(temp.Path);
    await journal.AppendAsync("fake-device", "/DCIM/a.jpg", "DCIM/a.jpg", 10, 10,
        JournalState.Completed, "abc", null, CancellationToken.None);
    var journalPath = Path.Combine(temp.Path, ".iphone-backup", "journal.jsonl");
    await File.AppendAllTextAsync(journalPath, "{broken");

    var latest = await journal.LoadLatestAsync("fake-device", CancellationToken.None);
    Assert(latest.Count == 1 && latest["/DCIM/a.jpg"].State == JournalState.Completed,
        "잘린 마지막 레코드 때문에 이전 기록을 읽지 못했습니다.");
}

static async Task AnalyzeBackupNeedsAsync()
{
    using var temp = new TemporaryDirectory();
    var current = CreateNamedItem("CURRENT.JPG", 10);
    var missing = CreateNamedItem("MISSING.JPG", 20);
    var changed = CreateNamedItem("CHANGED.MOV", 30);
    var fresh = CreateNamedItem("NEW.HEIC", 40);

    var currentPath = BackupPathResolver.GetDestinationPath(temp.Path, current.RelativePath);
    var changedPath = BackupPathResolver.GetDestinationPath(temp.Path, changed.RelativePath);
    Directory.CreateDirectory(Path.GetDirectoryName(currentPath)!);
    await File.WriteAllBytesAsync(currentPath, new byte[current.Size]);
    await File.WriteAllBytesAsync(changedPath, new byte[changed.Size - 1]);

    var journal = new BackupJournal(temp.Path);
    await journal.AppendAsync("fake-device", missing.RemotePath, missing.RelativePath, missing.Size, missing.Size,
        JournalState.Completed, null, null, CancellationToken.None);

    var analyzer = new BackupAnalyzer();
    var result = await analyzer.AnalyzeAsync([current, missing, changed, fresh], temp.Path, "fake-device",
        BackupAnalysisMode.Quick, null, CancellationToken.None);

    Assert(result.CurrentFiles == 1, "정상 파일 수가 올바르지 않습니다.");
    Assert(result.MissingFiles == 1, "누락 파일을 탐지하지 못했습니다.");
    Assert(result.ChangedFiles == 1, "크기 변경 파일을 탐지하지 못했습니다.");
    Assert(result.NewFiles == 1, "신규 파일을 탐지하지 못했습니다.");
    Assert(!current.IsSelected && missing.IsSelected && changed.IsSelected && fresh.IsSelected,
        "백업 필요 항목 자동 선택이 올바르지 않습니다.");
}

static async Task DetectHashMismatchAsync()
{
    using var temp = new TemporaryDirectory();
    var item = CreateNamedItem("HASH.JPG", 8);
    var destination = BackupPathResolver.GetDestinationPath(temp.Path, item.RelativePath);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    await File.WriteAllBytesAsync(destination, [1, 2, 3, 4, 5, 6, 7, 8]);

    var journal = new BackupJournal(temp.Path);
    await journal.AppendAsync("fake-device", item.RemotePath, item.RelativePath, item.Size, item.Size,
        JournalState.Completed, new string('0', 64), null, CancellationToken.None);

    var analyzer = new BackupAnalyzer();
    var result = await analyzer.AnalyzeAsync([item], temp.Path, "fake-device", BackupAnalysisMode.Precise,
        null, CancellationToken.None);

    Assert(result.HashMismatchFiles == 1, "해시 불일치를 탐지하지 못했습니다.");
    Assert(item.BackupNeed == BackupNeedStatus.HashMismatch && item.IsSelected,
        "해시 불일치 파일이 백업 대상으로 선택되지 않았습니다.");
}

static async Task RememberDeviceBackupPathAsync()
{
    using var temp = new TemporaryDirectory();
    var registry = new DeviceRegistry(Path.Combine(temp.Path, "devices.json"));
    var completed = DateTimeOffset.UtcNow;
    await registry.RememberSeenAsync("device-1", "My iPhone", "D:\\Photos", CancellationToken.None);
    await registry.RememberBackupAsync("device-1", "Renamed iPhone", "E:\\Backup", completed, CancellationToken.None);
    await registry.RememberScanAsync("device-1", "Renamed iPhone", 2758, TimeSpan.FromSeconds(42.5),
        CancellationToken.None);

    var saved = await registry.FindAsync("device-1", CancellationToken.None);
    if (saved is null)
    {
        throw new InvalidOperationException("등록 기기를 다시 읽지 못했습니다.");
    }
    Assert(saved.DisplayName == "Renamed iPhone" && saved.BackupPath == "E:\\Backup",
        "기기 이름 또는 백업 경로 갱신이 저장되지 않았습니다.");
    Assert(saved.LastBackupUtc == completed, "마지막 백업 시간이 저장되지 않았습니다.");
    Assert(saved.LastScanFileCount == 2758 && Math.Abs(saved.LastScanDurationSeconds - 42.5) < 0.001,
        "이전 스캔의 파일 수 또는 소요 시간이 저장되지 않았습니다.");
}

static async Task RecopyHashMismatchAsync()
{
    using var temp = new TemporaryDirectory();
    var data = Enumerable.Range(1, 16).Select(value => (byte)value).ToArray();
    var item = CreateItem(data.Length);
    item.BackupNeed = BackupNeedStatus.HashMismatch;
    var destination = BackupPathResolver.GetDestinationPath(temp.Path, item.RelativePath);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    await File.WriteAllBytesAsync(destination, new byte[data.Length]);

    await using var source = new FakeSource(data);
    var engine = new BackupEngine(source);
    var result = await engine.RunAsync([item], new BackupOptions(temp.Path), null, CancellationToken.None);

    Assert(result.CompletedFiles == 1 && source.RequestedOffsets.Count == 1,
        "해시 불일치 파일을 기존 파일로 건너뛰었습니다.");
    Assert(File.ReadAllBytes(destination).SequenceEqual(data), "해시 불일치 파일이 원본으로 교체되지 않았습니다.");
}

static async Task PersistMediaCatalogAsync()
{
    using var temp = new TemporaryDirectory();
    var cache = new MediaCatalogCache(temp.Path);
    var saved = await cache.SaveAsync(
        "adb|serial-1|dcim",
        [new CachedMediaFile(
            "/sdcard/DCIM/Camera/IMG_0001.JPG",
            "DCIM/Camera/IMG_0001.JPG",
            "IMG_0001.JPG",
            1234,
            DateTimeOffset.FromUnixTimeSeconds(1767225600),
            MediaKind.Photo)],
        CancellationToken.None);
    var loaded = await cache.LoadAsync("adb|serial-1|dcim", CancellationToken.None);
    Assert(saved && loaded?.Files.Count == 1 && loaded.Files[0].Size == 1234,
        "미디어 목록 캐시를 저장하거나 다시 읽지 못했습니다.");
    Assert(await cache.LoadAsync("mtp|other-device", CancellationToken.None) is null,
        "다른 장치의 캐시가 섞여 반환되었습니다.");
}

static async Task ExportPcFilesToSyncFolderAsync()
{
    using var temp = new TemporaryDirectory();
    var sourceDirectory = Path.Combine(temp.Path, "source");
    var destinationDirectory = Path.Combine(temp.Path, "destination");
    Directory.CreateDirectory(sourceDirectory);
    var sourcePath = Path.Combine(sourceDirectory, "IMG_1001.JPG");
    await File.WriteAllBytesAsync(sourcePath, [1, 2, 3, 4, 5]);

    var service = new LocalFolderExportService();
    var first = await service.TransferAsync(
        [sourcePath],
        destinationDirectory,
        OutboundConflictPolicy.SkipExactAndRename,
        verifySha256: true,
        progress: null,
        CancellationToken.None);
    var second = await service.TransferAsync(
        [sourcePath],
        destinationDirectory,
        OutboundConflictPolicy.SkipExactAndRename,
        verifySha256: true,
        progress: null,
        CancellationToken.None);

    var destinationPath = Path.Combine(destinationDirectory, "IMG_1001.JPG");
    Assert(first.CompletedFiles == 1 && second.SkippedFiles == 1,
        "PC 파일 전송 완료 또는 같은 파일 건너뛰기 판정이 올바르지 않습니다.");
    Assert(File.ReadAllBytes(destinationPath).SequenceEqual(new byte[] { 1, 2, 3, 4, 5 }),
        "동기화 폴더에 저장된 파일 내용이 원본과 다릅니다.");
    Assert(!File.Exists(destinationPath + ".partial"), "완료 후 .partial 파일이 남았습니다.");
}

static Task ResolveSeparatedMediaPathsAsync()
{
    using var temp = new TemporaryDirectory();
    var photo = CreateNamedItem("IMG_0001.HEIC", 10);
    var video = CreateNamedItem("IMG_0001.MOV", 20);
    var photoPath = BackupPathResolver.GetDestinationPath(temp.Path, photo, BackupFolderLayout.SeparateByMediaType);
    var videoPath = BackupPathResolver.GetDestinationPath(temp.Path, video, BackupFolderLayout.SeparateByMediaType);

    Assert(photoPath == Path.Combine(temp.Path, "Photos", "100APPLE", photo.Name),
        "사진 분리 경로가 올바르지 않습니다.");
    Assert(videoPath == Path.Combine(temp.Path, "Videos", "100APPLE", video.Name),
        "영상 분리 경로가 올바르지 않습니다.");
    return Task.CompletedTask;
}

static Task MatchSupplementalGroupsAsync()
{
    SupplementalFileFingerprint File(string name, long size) => new(name, size);
    var groups = new[]
    {
        new SupplementalMediaGroup("covered", [File("IMG_0001.HEIC", 10), File("IMG_0001.MOV", 20)]),
        new SupplementalMediaGroup("partial", [File("IMG_0002.HEIC", 30), File("IMG_0002.AAE", 3)]),
        new SupplementalMediaGroup("missing", [File("IMG_0003.JPG", 40)])
    };
    var local = new[]
    {
        File("img_0001.heic", 10), File("IMG_0001.MOV", 20), File("IMG_0002.HEIC", 30)
    };

    var result = SupplementalBackupMatcher.Match(groups, local);
    Assert(result[0].Status == SupplementalMatchStatus.Covered && !result[0].NeedsImport,
        "완전 일치 묶음을 중복으로 판정하지 못했습니다.");
    Assert(result[1].Status == SupplementalMatchStatus.Partial && result[1].NeedsImport,
        "일부 일치 묶음을 보충 대상으로 판정하지 못했습니다.");
    Assert(result[2].Status == SupplementalMatchStatus.Missing && result[2].NeedsImport,
        "누락 묶음을 보충 대상으로 판정하지 못했습니다.");

    var oneLocalForTwoGroups = SupplementalBackupMatcher.Match(
        [
            new SupplementalMediaGroup("first", [File("SAME.JPG", 50)]),
            new SupplementalMediaGroup("second", [File("SAME.JPG", 50)])
        ],
        [File("SAME.JPG", 50)]);
    Assert(oneLocalForTwoGroups[0].Status == SupplementalMatchStatus.Covered
           && oneLocalForTwoGroups[1].Status == SupplementalMatchStatus.Missing,
        "하나의 로컬 파일을 두 PTP 항목에 중복 대응했습니다.");

    var farApartDates = SupplementalBackupMatcher.Match(
        [new SupplementalMediaGroup("dated", [new SupplementalFileFingerprint(
            "DATED.JPG", 60, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))])],
        [new SupplementalFileFingerprint(
            "DATED.JPG", 60, new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero))]);
    Assert(farApartDates[0].Status == SupplementalMatchStatus.Missing,
        "촬영일이 크게 다른 같은 이름·크기 파일을 중복으로 판정했습니다.");
    return Task.CompletedTask;
}

static Task ParseAdbDevicesAsync()
{
    const string output = "List of devices attached\r\n" +
                          "R3CN123456 device product:o1sksx model:SM_G991N device:o1s transport_id:1\r\n" +
                          "ABCDEF unauthorized usb:1-2 transport_id:2\r\n";
    var devices = AdbBackupService.ParseDevices(output);
    Assert(devices.Count == 2, "ADB 장치 2대를 해석하지 못했습니다.");
    Assert(devices[0].IsAuthorized && devices[0].DisplayName == "SM G991N",
        "허용된 ADB 장치의 모델 또는 상태가 올바르지 않습니다.");
    Assert(!devices[1].IsAuthorized && devices[1].ToString().Contains("허용 필요", StringComparison.Ordinal),
        "미허용 ADB 장치 안내가 올바르지 않습니다.");
    return Task.CompletedTask;
}

static async Task AdbIncrementalBackupAsync()
{
    using var temp = new TemporaryDirectory();
    var device = new AdbDeviceInfo("serial-1", "device", "Pixel Test");
    var runner = new FakeAdbRunner(new Dictionary<string, byte[]>
    {
        ["/sdcard/DCIM/Camera/IMG_0001.JPG"] = [1, 2, 3],
        ["/sdcard/Movies/Trip/VID 0001.MP4"] = [4, 5, 6, 7]
    });
    var service = new AdbBackupService("fake-adb.exe", runner);
    var deviceRoot = AdbBackupService.GetDeviceDestinationDirectory(temp.Path, device);
    var existingPath = AdbBackupService.GetDestinationPath(
        deviceRoot, "DCIM/Camera/IMG_0001.JPG", MediaKind.Photo);
    Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
    await File.WriteAllBytesAsync(existingPath, [9, 9, 9]);

    var scan = await service.ScanAsync(
        device,
        temp.Path,
        AdbBackupService.DefaultMediaRoots,
        null,
        CancellationToken.None);
    Assert(runner.LastListingScript?.Contains("'{}' +", StringComparison.Ordinal) == true,
        "ADB 목록 조회가 파일별 stat 대신 일괄 stat 명령을 사용하지 않습니다.");
    Assert(scan.TotalFiles == 2 && scan.ExistingFiles == 1 && scan.PendingFileCount == 1,
        "ADB 기존 파일 증분 판정이 올바르지 않습니다.");

    var result = await service.BackupAsync(scan, null, CancellationToken.None);
    var videoPath = AdbBackupService.GetDestinationPath(
        deviceRoot, "Movies/Trip/VID 0001.MP4", MediaKind.Video);
    Assert(result.CompletedFiles == 1 && result.CopiedBytes == 4,
        "ADB Pull 결과 집계가 올바르지 않습니다.");
    Assert(File.ReadAllBytes(videoPath).SequenceEqual(new byte[] { 4, 5, 6, 7 }),
        "ADB Pull 파일이 올바른 대상에 저장되지 않았습니다.");
    Assert(!File.Exists(videoPath + ".partial"), "ADB Pull 완료 후 .partial 파일이 남았습니다.");
}

static async Task AdbPushTransferAsync()
{
    using var temp = new TemporaryDirectory();
    var first = Path.Combine(temp.Path, "PHOTO.JPG");
    var second = Path.Combine(temp.Path, "VIDEO CLIP.MP4");
    await File.WriteAllBytesAsync(first, [1, 2, 3]);
    await File.WriteAllBytesAsync(second, [4, 5, 6, 7]);

    var remote = new Dictionary<string, byte[]>(StringComparer.Ordinal)
    {
        ["/sdcard/DCIM/PC Import/PHOTO.JPG"] = [9, 9, 9]
    };
    var runner = new FakeAdbPushRunner(remote);
    var service = new AdbBackupService("fake-adb.exe", runner);
    var result = await service.PushFilesAsync(
        new AdbDeviceInfo("serial-1", "device", "Pixel Test"),
        [first, second],
        "/sdcard/DCIM/PC Import",
        OutboundConflictPolicy.SkipExactAndRename,
        verifySha256: false,
        progress: null,
        CancellationToken.None,
        retryCount: 0);

    Assert(result.CompletedFiles == 1 && result.SkippedFiles == 1 && result.FailedFiles == 0,
        "ADB Push 완료·건너뜀 집계가 올바르지 않습니다.");
    Assert(remote.TryGetValue("/sdcard/DCIM/PC Import/VIDEO CLIP.MP4", out var pushed)
           && pushed.SequenceEqual(new byte[] { 4, 5, 6, 7 }),
        "ADB Push 파일이 대상 폴더에 완성되지 않았습니다.");
    Assert(!remote.Keys.Any(path => path.EndsWith(".partial", StringComparison.Ordinal)),
        "ADB Push 완료 후 원격 .partial 파일이 남았습니다.");
    Assert(runner.MediaScanCount == 1, "ADB Push 완료 파일의 미디어 스캔을 요청하지 않았습니다.");
    Assert(runner.ShellCommands.Contains("mkdir -p '/sdcard/DCIM/PC Import'"),
        "ADB Push must quote a destination directory that contains spaces.");
    Assert(runner.ShellCommands.Contains(
            "mv -f '/sdcard/DCIM/PC Import/VIDEO CLIP.MP4.partial' '/sdcard/DCIM/PC Import/VIDEO CLIP.MP4'"),
        "ADB Push must quote completed file paths that contain spaces.");
}

static MediaItem CreateItem(int size) => new()
{
    RemotePath = "/DCIM/100APPLE/IMG_0001.JPG",
    RelativePath = "DCIM/100APPLE/IMG_0001.JPG",
    Name = "IMG_0001.JPG",
    Size = size,
    Kind = MediaKind.Photo,
    ModifiedUtc = DateTimeOffset.UtcNow,
    IsSelected = true
};

static MediaItem CreateNamedItem(string name, int size) => new()
{
    RemotePath = "/DCIM/100APPLE/" + name,
    RelativePath = "DCIM/100APPLE/" + name,
    Name = name,
    Size = size,
    Kind = name.EndsWith(".MOV", StringComparison.OrdinalIgnoreCase) ? MediaKind.Video : MediaKind.Photo,
    ModifiedUtc = DateTimeOffset.UtcNow,
    IsSelected = true
};

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

file sealed class FakeSource(byte[] data) : IDeviceMediaSource
{
    private int _downloadAttempts;
    public string? ConnectedDeviceId => "fake-device";
    public bool FailFirstDownload { get; init; }
    public List<long> RequestedOffsets { get; } = [];
    public int ReconnectCount { get; private set; }

    public Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeviceInfo>>([new DeviceInfo("fake-device", "Fake iPhone")]);

    public Task ConnectAsync(string deviceId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ReconnectAsync(CancellationToken cancellationToken)
    {
        ReconnectCount++;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<MediaItem>> EnumerateMediaAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MediaItem>>([]);

    public async Task DownloadFileAsync(
        string remotePath,
        string localPath,
        long resumeOffset,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        RequestedOffsets.Add(resumeOffset);
        _downloadAttempts++;
        if (FailFirstDownload && _downloadAttempts == 1)
        {
            throw new IOException("simulated disconnect");
        }

        await using var stream = new FileStream(localPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        stream.SetLength(resumeOffset);
        stream.Position = resumeOffset;
        await stream.WriteAsync(data.AsMemory((int)resumeOffset), cancellationToken);
        progress?.Report(data.Length);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

file sealed class FakeAdbRunner(IReadOnlyDictionary<string, byte[]> files) : IAdbCommandRunner
{
    public string? LastListingScript { get; private set; }

    public Task<AdbCommandResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (arguments.Contains("devices"))
        {
            return Task.FromResult(new AdbCommandResult(
                0, "List of devices attached\nserial-1 device model:Pixel_Test transport_id:1\n", string.Empty));
        }

        if (arguments.Contains("exec-out"))
        {
            LastListingScript = arguments[^1];
            var listing = string.Join('\n', files.Select(entry =>
                $"{entry.Value.Length}|1767225600|{entry.Key}"));
            return Task.FromResult(new AdbCommandResult(0, listing, string.Empty));
        }

        return Task.FromResult(new AdbCommandResult(0, "Android Debug Bridge version 1.0.41", string.Empty));
    }

    public async Task<AdbCommandResult> PullAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        string partialPath,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var remotePath = arguments[^2];
        if (!files.TryGetValue(remotePath, out var data))
        {
            return new AdbCommandResult(1, string.Empty, "remote file missing");
        }

        await File.WriteAllBytesAsync(partialPath, data, cancellationToken);
        progress?.Report(data.Length);
        return new AdbCommandResult(0, $"{remotePath}: 1 file pulled", string.Empty);
    }

    public Task<AdbCommandResult> PushAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(100);
        return Task.FromResult(new AdbCommandResult(0, "1 file pushed", string.Empty));
    }
}

file sealed class FakeAdbPushRunner(Dictionary<string, byte[]> files) : IAdbCommandRunner
{
    public int MediaScanCount { get; private set; }
    public List<string> ShellCommands { get; } = [];

    public Task<AdbCommandResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<string> commandArguments = arguments;
        var shellIndex = -1;
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index] == "shell")
            {
                shellIndex = index;
                break;
            }
        }

        if (shellIndex >= 0 && shellIndex + 1 < arguments.Count)
        {
            var shellCommand = arguments[shellIndex + 1];
            ShellCommands.Add(shellCommand);
            commandArguments = ParseShellCommand(shellCommand);
        }

        if (commandArguments.Contains("stat"))
        {
            return Task.FromResult(files.TryGetValue(commandArguments[^1], out var data)
                ? new AdbCommandResult(0, data.Length.ToString(), string.Empty)
                : new AdbCommandResult(1, string.Empty, "missing"));
        }

        if (commandArguments.Contains("mv"))
        {
            var source = commandArguments[^2];
            var destination = commandArguments[^1];
            if (!files.Remove(source, out var data))
            {
                return Task.FromResult(new AdbCommandResult(1, string.Empty, "partial missing"));
            }
            files[destination] = data;
        }
        else if (commandArguments.Contains("broadcast"))
        {
            MediaScanCount++;
        }

        return Task.FromResult(new AdbCommandResult(0, string.Empty, string.Empty));
    }

    public Task<AdbCommandResult> PullAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        string partialPath,
        IProgress<long>? progress,
        CancellationToken cancellationToken) =>
        Task.FromResult(new AdbCommandResult(1, string.Empty, "not used"));

    public async Task<AdbCommandResult> PushAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        files[arguments[^1]] = await File.ReadAllBytesAsync(arguments[^2], cancellationToken);
        progress?.Report(100);
        return new AdbCommandResult(0, "1 file pushed", string.Empty);
    }

    private static IReadOnlyList<string> ParseShellCommand(string command)
    {
        var result = new List<string>();
        var token = new StringBuilder();
        var inSingleQuotes = false;
        var inDoubleQuotes = false;

        foreach (var character in command)
        {
            if (character == '\'' && !inDoubleQuotes)
            {
                inSingleQuotes = !inSingleQuotes;
                continue;
            }

            if (character == '"' && !inSingleQuotes)
            {
                inDoubleQuotes = !inDoubleQuotes;
                continue;
            }

            if (char.IsWhiteSpace(character) && !inSingleQuotes && !inDoubleQuotes)
            {
                if (token.Length > 0)
                {
                    result.Add(token.ToString());
                    token.Clear();
                }
                continue;
            }

            token.Append(character);
        }

        if (token.Length > 0)
        {
            result.Add(token.ToString());
        }

        return result;
    }
}

file sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "iphone-backup-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
