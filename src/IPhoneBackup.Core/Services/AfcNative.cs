using System.Runtime.InteropServices;

namespace IPhoneBackup.Core.Services;

internal static class AfcNative
{
    private const string Library = "libimobiledevice-1.0.dll";

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int idevice_get_device_list(out IntPtr devices, out int count);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int idevice_device_list_free(IntPtr devices);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int idevice_new_with_options(
        out IntPtr device,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? udid,
        int options);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int idevice_free(IntPtr device);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_client_start_service(
        IntPtr device,
        out IntPtr client,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_client_free(IntPtr client);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_read_directory(
        IntPtr client,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        out IntPtr directoryInformation);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_get_file_info(
        IntPtr client,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        out IntPtr fileInformation);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_dictionary_free(IntPtr dictionary);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_file_open(
        IntPtr client,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
        int fileMode,
        out ulong handle);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_file_close(IntPtr client, ulong handle);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_file_read(
        IntPtr client,
        ulong handle,
        [Out] byte[] data,
        uint length,
        out uint bytesRead);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int afc_file_seek(IntPtr client, ulong handle, long offset, int whence);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr afc_strerror(int error);

    internal static string GetError(int code)
    {
        try
        {
            return Marshal.PtrToStringUTF8(afc_strerror(code)) ?? $"AFC 오류 {code}";
        }
        catch
        {
            return $"AFC 오류 {code}";
        }
    }

    internal static string GetDeviceError(int code) => code switch
    {
        0 => "성공",
        -1 => "잘못된 인수",
        -2 => "알 수 없는 장치 오류",
        -3 => "장치를 찾을 수 없음",
        -4 => "장치 데이터 부족",
        -5 => "연결 거부",
        -6 => "SSL 오류",
        -7 => "연결 시간 초과",
        _ => $"장치 오류 {code}"
    };
}

public sealed class AfcException(string operation, int errorCode)
    : IOException($"{operation}: {AfcNative.GetError(errorCode)} ({errorCode})")
{
    public int ErrorCode { get; } = errorCode;
}

public sealed class IPhoneDeviceException(string operation, int errorCode)
    : IOException($"{operation}: {AfcNative.GetDeviceError(errorCode)} ({errorCode})")
{
    public int ErrorCode { get; } = errorCode;
}
