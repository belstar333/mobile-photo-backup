using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public static class BackupPathResolver
{
    public static string GetDestinationPath(string root, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var cleanSegments = relativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => segment is not "." and not "..")
            .Select(SanitizeFileName)
            .ToArray();

        if (cleanSegments.Length == 0)
        {
            throw new InvalidDataException("유효하지 않은 대상 경로입니다.");
        }

        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine([root, .. cleanSegments]));
        if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("대상 폴더 밖으로 나가는 경로가 감지되었습니다.");
        }

        return fullPath;
    }

    public static string GetDestinationPath(string root, MediaItem item, BackupFolderLayout layout) =>
        GetDestinationPath(root, GetDestinationRelativePath(item, layout));

    public static string GetDestinationRelativePath(MediaItem item, BackupFolderLayout layout)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (layout == BackupFolderLayout.PreserveDcim)
        {
            return item.RelativePath;
        }

        var category = item.Kind switch
        {
            MediaKind.Photo => "Photos",
            MediaKind.Video => "Videos",
            MediaKind.Sidecar => "Sidecars",
            _ => "Other"
        };
        var relativePath = item.RelativePath.Replace('\\', '/').TrimStart('/');
        if (relativePath.StartsWith("DCIM/", StringComparison.OrdinalIgnoreCase))
        {
            relativePath = relativePath[5..];
        }

        return $"{category}/{relativePath}";
    }

    private static string SanitizeFileName(string segment)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = segment.Select(character => invalid.Contains(character) ? '_' : character).ToArray();
        var result = new string(chars).TrimEnd(' ', '.');
        return string.IsNullOrWhiteSpace(result) ? "_" : result;
    }
}
