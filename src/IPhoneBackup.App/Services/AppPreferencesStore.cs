using System.IO;
using System.Text.Json;

namespace IPhoneBackup.App.Services;

public sealed class AppPreferences
{
    public string Language { get; set; } = "English";
    public string UiMode { get; set; } = "Simple";
    public bool AutoLoadAppleFiles { get; set; } = true;
    public bool AutoLoadAndroidFiles { get; set; } = true;
    public bool MtpCameraRollOnly { get; set; } = true;
    public bool IncludeAaeFiles { get; set; } = true;
    public bool ShowActionNotifications { get; set; } = true;
    public bool AutoSelectNeededFiles { get; set; } = true;
    public string FolderLayout { get; set; } = "SeparateByMediaType";
    public string ExistingFilePolicy { get; set; } = "SkipExact";
    public bool VerifyNewFilesWithSha256 { get; set; }
}

public sealed class AppPreferencesStore(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public AppPreferences Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return new AppPreferences();
            }

            var preferences = JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(path), JsonOptions)
                              ?? new AppPreferences();
            preferences.Language = preferences.Language.Equals("Korean", StringComparison.OrdinalIgnoreCase)
                ? "Korean"
                : "English";
            preferences.UiMode = preferences.UiMode.Equals("Advanced", StringComparison.OrdinalIgnoreCase)
                ? "Advanced"
                : "Simple";
            preferences.FolderLayout = preferences.FolderLayout == "PreserveDcim"
                ? "PreserveDcim"
                : "SeparateByMediaType";
            preferences.ExistingFilePolicy = preferences.ExistingFilePolicy == "Overwrite"
                ? "Overwrite"
                : "SkipExact";
            return preferences;
        }
        catch (JsonException)
        {
            return new AppPreferences();
        }
        catch (IOException)
        {
            return new AppPreferences();
        }
        catch (UnauthorizedAccessException)
        {
            return new AppPreferences();
        }
    }

    public void Save(AppPreferences preferences)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(preferences, JsonOptions));
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch (IOException)
        {
            // 설정 저장 실패는 현재 세션의 동작을 중단시키지 않습니다.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
