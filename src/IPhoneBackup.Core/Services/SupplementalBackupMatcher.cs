namespace IPhoneBackup.Core.Services;

public sealed record SupplementalFileFingerprint(
    string Name,
    long Size,
    DateTimeOffset? Date = null);

public sealed record SupplementalMediaGroup(
    string Key,
    IReadOnlyList<SupplementalFileFingerprint> Files);

public enum SupplementalMatchStatus
{
    Covered,
    Partial,
    Missing
}

public sealed record SupplementalGroupMatch(
    SupplementalMediaGroup Group,
    SupplementalMatchStatus Status,
    int MatchedFiles)
{
    public int TotalFiles => Group.Files.Count;
    public long TotalBytes => Group.Files.Sum(file => file.Size);
    public bool NeedsImport => Status != SupplementalMatchStatus.Covered;
}

public static class SupplementalBackupMatcher
{
    public static IReadOnlyList<SupplementalGroupMatch> Match(
        IReadOnlyList<SupplementalMediaGroup> groups,
        IEnumerable<SupplementalFileFingerprint> localFiles)
    {
        var available = localFiles
            .GroupBy(CreateKey)
            .ToDictionary(group => group.Key, group => group.ToList());
        var results = new List<SupplementalGroupMatch>(groups.Count);

        foreach (var group in groups)
        {
            var pendingConsumption = new Dictionary<FingerprintKey, List<int>>();
            var matchedFiles = 0;
            foreach (var required in group.Files)
            {
                var key = CreateKey(required);
                var alreadyReserved = pendingConsumption.GetValueOrDefault(key) ?? [];
                if (!available.TryGetValue(key, out var candidates))
                {
                    continue;
                }

                var candidateIndex = candidates
                    .Select((item, index) => new { Item = item, Index = index })
                    .Where(candidate => !alreadyReserved.Contains(candidate.Index))
                    .Where(candidate => DatesAreCompatible(required.Date, candidate.Item.Date))
                    .OrderBy(candidate => DateDistance(required.Date, candidate.Item.Date))
                    .Select(candidate => candidate.Index)
                    .DefaultIfEmpty(-1)
                    .First();
                if (candidateIndex < 0)
                {
                    continue;
                }

                if (!pendingConsumption.TryGetValue(key, out var reserved))
                {
                    reserved = [];
                    pendingConsumption[key] = reserved;
                }

                reserved.Add(candidateIndex);
                matchedFiles++;
            }

            var covered = matchedFiles == group.Files.Count;

            if (covered)
            {
                foreach (var pair in pendingConsumption)
                {
                    foreach (var consumedIndex in pair.Value.OrderByDescending(index => index))
                    {
                        available[pair.Key].RemoveAt(consumedIndex);
                    }
                }
            }

            results.Add(new SupplementalGroupMatch(
                group,
                covered
                    ? SupplementalMatchStatus.Covered
                    : matchedFiles > 0 ? SupplementalMatchStatus.Partial : SupplementalMatchStatus.Missing,
                matchedFiles));
        }

        return results;
    }

    private static FingerprintKey CreateKey(SupplementalFileFingerprint file) =>
        new(file.Name.Trim().ToUpperInvariant(), Math.Max(0, file.Size));

    private static bool DatesAreCompatible(DateTimeOffset? left, DateTimeOffset? right) =>
        !left.HasValue || !right.HasValue || DateDistance(left, right) <= TimeSpan.FromHours(36);

    private static TimeSpan DateDistance(DateTimeOffset? left, DateTimeOffset? right) =>
        left.HasValue && right.HasValue
            ? (left.Value - right.Value).Duration()
            : TimeSpan.Zero;

    private readonly record struct FingerprintKey(string Name, long Size);
}
