using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public static class OmniSourceGuard
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 256
    };

    public static string ReviewedSourceArchiveDirectory(ProviderId provider, string sourceHash)
    {
        if (sourceHash.Length != 64 || sourceHash.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidDataException("A reviewed source archive requires an exact SHA-256 hash.");
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
            throw new DirectoryNotFoundException("Local application data is unavailable for reviewed source evidence.");
        return Path.Combine(localData, "MidsReborn", "DatabaseBuilder", "ReviewedSources",
            provider.ToString(), sourceHash.ToLowerInvariant());
    }

    public static void ArchiveReviewedSource(ProviderId provider, string sourceDirectory,
        string sourcePath, string expectedHash)
    {
        if (!ComputeHash(sourceDirectory, sourcePath).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Reviewed source '{sourcePath}' changed before it could be archived.");
        var relativePath = sourcePath.Split('#', 2)[0].Replace('/', Path.DirectorySeparatorChar);
        var sourceRoot = Path.GetFullPath(sourceDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var sourceFile = Path.GetFullPath(Path.Combine(sourceRoot, relativePath));
        var archiveRoot = Path.GetFullPath(ReviewedSourceArchiveDirectory(provider, expectedHash))
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var archiveFile = Path.GetFullPath(Path.Combine(archiveRoot, relativePath));
        if (!sourceFile.StartsWith(sourceRoot, StringComparison.OrdinalIgnoreCase) ||
            !archiveFile.StartsWith(archiveRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A reviewed source path escaped its export or archive directory.");
        if (!File.Exists(archiveFile))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(archiveFile)!);
            File.Copy(sourceFile, archiveFile);
        }
        if (!ComputeHash(archiveRoot, sourcePath).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Reviewed source archive '{archiveFile}' failed its hash check.");
    }

    public static string ComputeHash(string sourceDirectory, string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory) || string.IsNullOrWhiteSpace(sourcePath))
        {
            return string.Empty;
        }

        var fragmentIndex = sourcePath.IndexOf('#');
        var relativePath = fragmentIndex < 0 ? sourcePath : sourcePath[..fragmentIndex];
        var fragment = fragmentIndex < 0 ? string.Empty : sourcePath[(fragmentIndex + 1)..];
        var root = Path.GetFullPath(sourceDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.IsPathRooted(relativePath)
            ? Path.GetFullPath(relativePath)
            : Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
        {
            return string.Empty;
        }

        var bytes = File.ReadAllBytes(candidate);
        if (string.IsNullOrWhiteSpace(fragment))
        {
            return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }

        using var document = JsonDocument.Parse(bytes, JsonOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("name", out var name) ||
                !StringComparer.OrdinalIgnoreCase.Equals(name.GetString(), fragment))
            {
                continue;
            }

            var itemBytes = Encoding.UTF8.GetBytes(item.GetRawText());
            return Convert.ToHexString(SHA256.HashData(itemBytes)).ToLowerInvariant();
        }

        return string.Empty;
    }

    public static string ReadSourceRevision(string sourceDirectory)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory)) return string.Empty;
        var powersIndex = Path.Combine(Path.GetFullPath(sourceDirectory), "powers", "index.json");
        if (!File.Exists(powersIndex)) return string.Empty;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(powersIndex), JsonOptions);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("revision", out var revision) &&
                   revision.ValueKind == JsonValueKind.String
                ? revision.GetString()?.Trim() ?? string.Empty
                : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
