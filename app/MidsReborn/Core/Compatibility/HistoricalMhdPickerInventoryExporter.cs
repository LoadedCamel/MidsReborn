using System.Security.Cryptography;
using System.Text.Json;
using Mids_Reborn.Core.Base.Data_Classes;
using MidsReborn.Data;

namespace Mids_Reborn.Core.Compatibility;

/// <summary>
/// Transitional, read-only bridge from the existing I12.mhd reader to the neutral
/// historical picker inventory consumed by DatabaseBuilder. The builder itself never
/// parses MHD and the generated inventory is evidence only: it cannot approve a catalog.
/// </summary>
public static class HistoricalMhdPickerInventoryExporter
{
    public static void Export(
        string source,
        string outputPath,
        ProviderId provider,
        string sourceBranch,
        string sourceRevision,
        bool overwrite)
    {
        if (provider == ProviderId.Unknown)
            throw new ArgumentException("A provider is required.", nameof(provider));
        if (string.IsNullOrWhiteSpace(sourceBranch) || string.IsNullOrWhiteSpace(sourceRevision))
            throw new ArgumentException("Source branch and revision provenance are required.");

        var sourcePath = ResolveSourcePath(source);
        IDatabase historicalDatabase = new Database();
        if (!DatabaseAPI.LoadMainDatabase(Path.GetDirectoryName(sourcePath)!, ref historicalDatabase))
            throw new InvalidDataException($"The historical database '{sourcePath}' could not be read.");
        if (!DatabaseAPI.LoadServerData(Path.GetDirectoryName(sourcePath)!))
            throw new InvalidDataException($"The historical database beside '{sourcePath}' has no readable SData provider profile.");

        var nextOrderBySurface = new Dictionary<PlannerSurface, int>();
        var entries = SpecialPowerCatalog.GetHistoricalMhdPickerPlacements(historicalDatabase)
            .Select(item =>
            {
                var order = nextOrderBySurface.GetValueOrDefault(item.Surface);
                nextOrderBySurface[item.Surface] = order + 1;
                return new InventoryEntry(
                    $"{ToSnakeCase(item.Surface.ToString())}:{item.Power.FullName}",
                    new DataKey("power", item.Power.FullName).Value,
                    item.Power.DisplayName,
                    ToSnakeCase(item.Surface.ToString()),
                    ToSnakeCase(item.Audience.ToString()),
                    order);
            })
            .DistinctBy(item => item.LegacyIdentity, StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item.Surface, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Order)
            .ThenBy(item => item.LegacyIdentity, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (entries.Length == 0)
            throw new InvalidDataException($"The historical database '{sourcePath}' produced no special-power picker entries.");

        using var sourceStream = File.OpenRead(sourcePath);
        var inventory = new InventoryFile(
            1,
            provider.ToString().ToLowerInvariant(),
            CreateEvidenceReference(source),
            Convert.ToHexString(SHA256.HashData(sourceStream)).ToLowerInvariant(),
            sourceBranch,
            sourceRevision,
            entries);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
        WriteAtomic(outputPath, JsonSerializer.Serialize(inventory, options), overwrite);
    }

    private static string ResolveSourcePath(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("An I12.mhd file or its database directory is required.", nameof(source));
        var fullPath = Path.GetFullPath(source);
        var path = Directory.Exists(fullPath) ? Path.Combine(fullPath, AppDataPaths.FileDb) : fullPath;
        if (!File.Exists(path) || !Path.GetFileName(path).Equals(AppDataPaths.FileDb, StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException("The source must resolve to an existing I12.mhd file.", path);
        return path;
    }

    private static string CreateEvidenceReference(string source)
    {
        var reference = Directory.Exists(source) ? Path.Combine(source, AppDataPaths.FileDb) : source;
        return reference.Replace(Path.DirectorySeparatorChar, '/');
    }

    private static void WriteAtomic(string outputPath, string content, bool overwrite)
    {
        var fullPath = Path.GetFullPath(outputPath);
        if (File.Exists(fullPath) && !overwrite)
            throw new IOException($"'{fullPath}' already exists. Pass --overwrite to replace it.");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporary = Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, content, new System.Text.UTF8Encoding(false));
            File.Move(temporary, fullPath, overwrite);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static string ToSnakeCase(string value)
    {
        var result = new System.Text.StringBuilder(value.Length + 4);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsUpper(character) && index > 0) result.Append('_');
            result.Append(char.ToLowerInvariant(character));
        }
        return result.ToString();
    }

    private sealed record InventoryFile(
        int SchemaVersion,
        string Provider,
        string SourcePath,
        string SourceSha256,
        string SourceBranch,
        string SourceRevision,
        IReadOnlyList<InventoryEntry> Entries);

    private sealed record InventoryEntry(
        string LegacyIdentity,
        string TargetKey,
        string DisplayName,
        string Surface,
        string Audience,
        int Order);
}
