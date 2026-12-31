namespace Mids_Reborn.Core.DatabaseSessions;

/// <summary>
/// Removes the obsolete schema-7 runtime cache once per process. Schema-8
/// packages carry their compiled runtime, so this disk cache must never be
/// recreated or consulted by the application.
/// </summary>
internal static class ProviderRuntimeSnapshotCache
{
    private static int _cleanupAttempted;

    public static void CleanupObsoleteCache()
    {
        if (Interlocked.Exchange(ref _cleanupAttempted, 1) != 0)
        {
            return;
        }

        try
        {
            var applicationRoot = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MidsReborn"));
            var cacheRoot = Path.GetFullPath(Path.Combine(applicationRoot, "RuntimeDatabaseCache", "v1"));

            if (!cacheRoot.StartsWith(applicationRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (Directory.Exists(cacheRoot))
            {
                Directory.Delete(cacheRoot, recursive: true);
            }

            var parent = Path.GetDirectoryName(cacheRoot);
            if (!string.IsNullOrWhiteSpace(parent) &&
                Directory.Exists(parent) &&
                !Directory.EnumerateFileSystemEntries(parent).Any())
            {
                Directory.Delete(parent);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup is best effort. A locked legacy cache must not prevent startup.
        }
    }
}
