using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace IPhoneBackup.Core.Models;

public enum MediaKind
{
    Photo,
    Video,
    Sidecar,
    Other
}

public enum TransferStatus
{
    Waiting,
    Transferring,
    Completed,
    Skipped,
    Paused,
    Failed
}

public enum BackupNeedStatus
{
    Unknown,
    New,
    Current,
    MissingBackup,
    Changed,
    HashMismatch
}

public sealed class MediaItem : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private TransferStatus _status = TransferStatus.Waiting;
    private long _bytesTransferred;
    private string? _message;
    private BackupNeedStatus _backupNeed = BackupNeedStatus.Unknown;

    public required string RemotePath { get; init; }
    public required string RelativePath { get; init; }
    public required string Name { get; init; }
    public required long Size { get; init; }
    public DateTimeOffset? ModifiedUtc { get; init; }
    public required MediaKind Kind { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public TransferStatus Status
    {
        get => _status;
        set
        {
            if (SetField(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public long BytesTransferred
    {
        get => _bytesTransferred;
        set
        {
            if (SetField(ref _bytesTransferred, value))
            {
                OnPropertyChanged(nameof(ProgressPercent));
            }
        }
    }

    public string? Message
    {
        get => _message;
        set => SetField(ref _message, value);
    }

    public BackupNeedStatus BackupNeed
    {
        get => _backupNeed;
        set
        {
            if (SetField(ref _backupNeed, value))
            {
                OnPropertyChanged(nameof(BackupNeedText));
                OnPropertyChanged(nameof(IsBackupNeeded));
            }
        }
    }

    public bool IsBackupNeeded => BackupNeed is BackupNeedStatus.New
        or BackupNeedStatus.MissingBackup
        or BackupNeedStatus.Changed
        or BackupNeedStatus.HashMismatch;

    public string BackupNeedText => BackupNeed switch
    {
        BackupNeedStatus.New => "신규",
        BackupNeedStatus.Current => "정상",
        BackupNeedStatus.MissingBackup => "백업본 누락",
        BackupNeedStatus.Changed => "변경/크기 불일치",
        BackupNeedStatus.HashMismatch => "해시 불일치",
        _ => "미검사"
    };

    public double ProgressPercent => Size <= 0 ? 0 : Math.Clamp(BytesTransferred * 100d / Size, 0, 100);

    public string StatusText => Status switch
    {
        TransferStatus.Waiting => "대기",
        TransferStatus.Transferring => "전송 중",
        TransferStatus.Completed => "완료",
        TransferStatus.Skipped => "건너뜀",
        TransferStatus.Paused => "일시정지",
        TransferStatus.Failed => "실패",
        _ => Status.ToString()
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
