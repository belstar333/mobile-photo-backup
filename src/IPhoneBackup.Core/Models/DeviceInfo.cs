namespace IPhoneBackup.Core.Models;

public sealed record DeviceInfo(string Id, string DisplayName)
{
    public override string ToString() => DisplayName;
}

