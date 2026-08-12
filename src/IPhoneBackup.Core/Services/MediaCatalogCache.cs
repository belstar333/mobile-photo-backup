using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IPhoneBackup.Core.Models;

namespace IPhoneBackup.Core.Services;

public sealed record CachedMediaFile(
    string RemotePath,
    string RelativePath,
    string Name,
    long Size,
    DateTimeOffset? ModifiedUtc,
    MediaKind Kind);

public sealed record MediaCatalogSnapshot(
    DateTimeOffset CapturedUtc,
    List<CachedMediaFile> Files);

public sealed class MediaCatalogCache(string directory)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<MediaCatalogSnapshot?> LoadAsync(string cacheKey, CancellationToken cancellationToken)
    {
        var path = GetPath(cacheKey);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<MediaCatalogSnapshot>(
                stream,
                _jsonOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> SaveAsync(
        string cacheKey,
        IEnumerable<CachedMediaFile> files,
        CancellationToken cancellationToken)
    {
        var path = GetPath(cacheKey);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(directory);
            var temporaryPath = path + ".tmp";
            var snapshot = new MediaCatalogSnapshot(DateTimeOffset.UtcNow, files.ToList());
            await using (var stream = new FileStream(
                             temporaryPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, _jsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, path, overwrite: true);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private string GetPath(string cacheKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey))).ToLowerInvariant();
        return Path.Combine(directory, hash + ".json");
    }
}
