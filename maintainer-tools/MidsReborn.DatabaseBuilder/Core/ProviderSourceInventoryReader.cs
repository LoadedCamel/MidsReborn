using System.Text.Json;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public static class ProviderSourceInventoryReader
{
    public static async Task<IReadOnlySet<string>> ReadPowerKeysAsync(
        string sourceDirectory,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(sourceDirectory)) throw new DirectoryNotFoundException(sourceDirectory);
        var keys = new HashSet<string>(DataKeyComparer.Instance);
        var normalizer = new OmniRecordNormalizer();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(sourceDirectory, "powers"), "*.json", SearchOption.AllDirectories)
                     .OrderBy(path => Path.GetRelativePath(sourceDirectory, path), StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var normalized = await normalizer.ReadAsync(sourceDirectory, path, cancellationToken).ConfigureAwait(false);
                foreach (var item in normalized.Where(item => item.Record.Kind == MidsReborn.Data.RecordKind.Power))
                    keys.Add(item.Record.Key);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Provider source '{path}' is not valid JSON: {ex.Message}", ex);
            }
        }
        return keys;
    }
}
