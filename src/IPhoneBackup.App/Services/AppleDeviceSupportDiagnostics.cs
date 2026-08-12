using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace IPhoneBackup.App.Services;

public sealed record AppleDeviceSupportStatus(
    bool ServiceRegistered,
    bool ServiceProcessRunning,
    string? ServiceExecutable)
{
    public bool IsAvailable => ServiceRegistered || ServiceProcessRunning;
}

public static class AppleDeviceSupportDiagnostics
{
    private const string ServiceRegistryPath =
        @"SYSTEM\CurrentControlSet\Services\Apple Mobile Device Service";

    public static AppleDeviceSupportStatus Detect()
    {
        var serviceRegistered = false;
        string? serviceExecutable = null;

        try
        {
            using var serviceKey = Registry.LocalMachine.OpenSubKey(ServiceRegistryPath);
            serviceRegistered = serviceKey is not null;
            serviceExecutable = serviceKey?.GetValue("ImagePath") as string;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            // 진단 정보를 읽지 못해도 장치 검색 자체는 계속 진행한다.
        }

        var serviceProcessRunning = false;
        try
        {
            serviceProcessRunning = Process.GetProcessesByName("AppleMobileDeviceService").Length > 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 제한된 Windows 환경에서는 다른 프로세스 조회가 거부될 수 있다.
        }

        return new AppleDeviceSupportStatus(
            serviceRegistered,
            serviceProcessRunning,
            serviceExecutable);
    }
}
