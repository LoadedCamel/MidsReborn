namespace MidsReborn.DatabaseBuilder.Core;

internal static class OmniSourceFileDiscovery
{
    public static List<string> EnumerateRecords(string sourceDirectory) =>
        Directory.EnumerateFiles(sourceDirectory, "*.json", SearchOption.AllDirectories)
            .Where(path => !Path.GetFileName(path).Equals("entity_names.json", StringComparison.OrdinalIgnoreCase))
            // Assets are curated separately from data-only provider packages.
            // Omni's asset inventory is not a gameplay record.
            .Where(path => !Path.GetRelativePath(sourceDirectory, path)
                .Replace('\\', '/')
                .Equals("assets/manifest.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetRelativePath(sourceDirectory, path), StringComparer.OrdinalIgnoreCase)
            .ToList();
}
