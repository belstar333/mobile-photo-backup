using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using IPhoneBackup.Core.Models;
using IPhoneBackup.App.Services;

namespace IPhoneBackup.App.Converters;

public sealed class ByteSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not long bytes)
        {
            return "—";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var size = (double)bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.#} {units[unit]}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MediaKindConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        MediaKind.Photo => UiTextLocalizer.IsEnglish ? "Photo" : "사진",
        MediaKind.Video => UiTextLocalizer.IsEnglish ? "Video" : "동영상",
        MediaKind.Sidecar => UiTextLocalizer.IsEnglish ? "Edit info" : "편집 정보",
        _ => UiTextLocalizer.IsEnglish ? "Other" : "기타"
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class TransferStatusTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        TransferStatus.Waiting => UiTextLocalizer.IsEnglish ? "Waiting" : "대기",
        TransferStatus.Transferring => UiTextLocalizer.IsEnglish ? "Transferring" : "전송 중",
        TransferStatus.Completed => UiTextLocalizer.IsEnglish ? "Completed" : "완료",
        TransferStatus.Skipped => UiTextLocalizer.IsEnglish ? "Skipped" : "건너뜀",
        TransferStatus.Paused => UiTextLocalizer.IsEnglish ? "Paused" : "일시정지",
        TransferStatus.Failed => UiTextLocalizer.IsEnglish ? "Failed" : "실패",
        _ => value?.ToString() ?? string.Empty
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BackupNeedTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        BackupNeedStatus.New => UiTextLocalizer.IsEnglish ? "New" : "신규",
        BackupNeedStatus.Current => UiTextLocalizer.IsEnglish ? "Current" : "정상",
        BackupNeedStatus.MissingBackup => UiTextLocalizer.IsEnglish ? "Missing backup" : "백업본 누락",
        BackupNeedStatus.Changed => UiTextLocalizer.IsEnglish ? "Changed / size mismatch" : "변경/크기 불일치",
        BackupNeedStatus.HashMismatch => UiTextLocalizer.IsEnglish ? "Hash mismatch" : "해시 불일치",
        _ => UiTextLocalizer.IsEnglish ? "Not checked" : "미검사"
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class LocalizedTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string text ? UiTextLocalizer.ToCurrent(text) : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        TransferStatus.Completed => new SolidColorBrush(Color.FromRgb(103, 232, 194)),
        TransferStatus.Skipped => new SolidColorBrush(Color.FromRgb(147, 197, 253)),
        TransferStatus.Failed => new SolidColorBrush(Color.FromRgb(255, 125, 137)),
        TransferStatus.Transferring => new SolidColorBrush(Color.FromRgb(251, 191, 36)),
        _ => new SolidColorBrush(Color.FromRgb(154, 169, 191))
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BackupNeedBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        BackupNeedStatus.New => new SolidColorBrush(Color.FromRgb(18, 119, 198)),
        BackupNeedStatus.Current => new SolidColorBrush(Color.FromRgb(14, 136, 101)),
        BackupNeedStatus.MissingBackup => new SolidColorBrush(Color.FromRgb(196, 91, 16)),
        BackupNeedStatus.Changed => new SolidColorBrush(Color.FromRgb(184, 74, 92)),
        BackupNeedStatus.HashMismatch => new SolidColorBrush(Color.FromRgb(164, 54, 176)),
        _ => new SolidColorBrush(Color.FromRgb(93, 107, 122))
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
