using System.ComponentModel;
using System.Runtime.CompilerServices;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.App;

public sealed class PcTransferItem : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private TransferStatus _status = TransferStatus.Waiting;
    private string? _message;
    private double _progressPercent;

    public required string LocalPath { get; init; }
    public required string Name { get; init; }
    public required long Size { get; init; }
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

    public string? Message
    {
        get => _message;
        set => SetField(ref _message, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        set => SetField(ref _progressPercent, Math.Clamp(value, 0, 100));
    }

    public string StatusText => Status switch
    {
        TransferStatus.Waiting => "대기",
        TransferStatus.Transferring => "전송 중",
        TransferStatus.Completed => "완료",
        TransferStatus.Skipped => "건너뜀",
        TransferStatus.Paused => "중단",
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
