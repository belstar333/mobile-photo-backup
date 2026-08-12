using IPhoneBackup.App.Services;
using Windows.Media.Import;

var supported = await PhotoImportManager.IsSupportedAsync();
var sources = supported
    ? await PhotoImportManager.FindAllSourcesAsync()
    : [];

Console.WriteLine($"PTP_SUPPORTED={supported}");
Console.WriteLine($"PTP_SOURCE_COUNT={sources.Count}");
foreach (var source in sources)
{
    Console.WriteLine($"PTP_SOURCE={source.DisplayName}");
}

var service = new PtpSupplementalBackupService();
var androidDevices = await service.GetAndroidDevicesAsync(CancellationToken.None);
Console.WriteLine($"ANDROID_MTP_COUNT={androidDevices.Count}");
foreach (var device in androidDevices)
{
    Console.WriteLine($"ANDROID_MTP={device.Manufacturer}|{device.DisplayName}");
}
