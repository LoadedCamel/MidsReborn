using System.Security.Cryptography;
using SkiaSharp;

namespace Mids_Reborn.Core.DatabaseSessions;

/// <summary>
/// Isolates provider/custom image changes made by the legacy database editor. The editor sees
/// this directory as its provider overlay, so active provider and installed custom bundles
/// are never mutated before a validated bundle transaction is committed.
/// </summary>
public sealed class LocalDatabaseAssetWorkspace : IDisposable
{
    private readonly Dictionary<string, string> _baseline;
    private readonly HashSet<string> _removed = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<string> _sourceAssetsRoots;
    private bool _disposed;

    private LocalDatabaseAssetWorkspace(
        string root,
        IReadOnlyList<string> sourceAssetsRoots,
        Dictionary<string, string> baseline)
    {
        Root = root;
        AssetsRoot = Path.Combine(root, "Assets");
        _sourceAssetsRoots = sourceAssetsRoots;
        _baseline = baseline;
    }

    public string Root { get; }
    public string AssetsRoot { get; }

    public IReadOnlyCollection<string> ChangedAssets
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var current = CaptureHashes(AssetsRoot);
            return _baseline.Keys.Union(current.Keys, StringComparer.OrdinalIgnoreCase).Union(_removed)
                .Where(path => !_baseline.TryGetValue(path, out var before) ||
                               !current.TryGetValue(path, out var after) ||
                               !string.Equals(before, after, StringComparison.OrdinalIgnoreCase) ||
                               _removed.Contains(path))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public bool IsDirty => ChangedAssets.Count > 0;

    public async Task<string> ImportImageAsync(
        string sourcePath,
        string category,
        string? preferredFileName = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source)) throw new FileNotFoundException("The selected image does not exist.", source);
        ValidatePng(source);
        var normalizedCategory = category.Replace('\\', '/').Trim('/');
        if (normalizedCategory.Length == 0 || normalizedCategory.Split('/').Any(segment =>
                segment.Length == 0 || segment is "." or ".." || segment.IndexOfAny([':', '\0']) >= 0))
            throw new InvalidDataException($"Asset category '{category}' is invalid.");
        var fileName = Path.GetFileName(string.IsNullOrWhiteSpace(preferredFileName)
            ? source
            : preferredFileName.Trim());
        if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal))
            throw new InvalidDataException("Imported images require a simple .png file name.");
        var destination = ResolveContainedPath(AssetsRoot, $"{normalizedCategory}/{fileName}");
        _removed.Remove($"{normalizedCategory}/{fileName}");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination))
        {
            using var sourceStream = File.OpenRead(source);
            using var destinationStream = File.OpenRead(destination);
            var sourceHash = Convert.ToHexString(SHA256.HashData(sourceStream));
            var destinationHash = Convert.ToHexString(SHA256.HashData(destinationStream));
            if (!sourceHash.Equals(destinationHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    $"An asset named '{fileName}' already exists in {normalizedCategory} with different image data. Rename the file before importing it.");
            return fileName;
        }
        foreach (var sourceAssetsRoot in _sourceAssetsRoots)
        {
            var inherited = ResolveContainedPath(sourceAssetsRoot, $"{normalizedCategory}/{fileName}");
            if (!File.Exists(inherited)) continue;
            using var sourceStream = File.OpenRead(source);
            using var inheritedStream = File.OpenRead(inherited);
            var sourceHash = Convert.ToHexString(SHA256.HashData(sourceStream));
            var inheritedHash = Convert.ToHexString(SHA256.HashData(inheritedStream));
            if (!sourceHash.Equals(inheritedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    $"An inherited asset named '{fileName}' already exists in {normalizedCategory} with different image data. Rename the file before importing it.");
            return fileName;
        }
        await using var input = new FileStream(
            source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(
            destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        return fileName;
    }

    public void RemoveImage(string relativePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = relativePath.Replace('\\', '/').Trim('/');
        if (!normalized.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Only PNG assets can be removed from a database asset workspace.");
        var overlayPath = ResolveContainedPath(AssetsRoot, normalized);
        if (!File.Exists(overlayPath) && !_sourceAssetsRoots.Any(root =>
                File.Exists(ResolveContainedPath(root, normalized))))
            throw new FileNotFoundException("The database asset does not exist.", normalized);
        if (File.Exists(overlayPath)) File.Delete(overlayPath);
        _removed.Add(normalized);
    }

    public static async Task<LocalDatabaseAssetWorkspace> CreateAsync(
        string sourceOverlayRoot,
        CancellationToken cancellationToken = default)
        => await CreateAsync([sourceOverlayRoot], cancellationToken).ConfigureAwait(false);

    public static async Task<LocalDatabaseAssetWorkspace> CreateAsync(
        IReadOnlyList<string> sourceOverlayRoots,
        CancellationToken cancellationToken = default)
    {
        var root = Path.Combine(Path.GetTempPath(), "MidsReborn", "DatabaseEditor", Guid.NewGuid().ToString("N"));
        var assetsRoot = Path.Combine(root, "Assets");
        Directory.CreateDirectory(assetsRoot);
        var sourceAssets = sourceOverlayRoots
            .Select(path => Path.Combine(Path.GetFullPath(path), "Assets"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        await Task.CompletedTask;
        return new LocalDatabaseAssetWorkspace(
            root,
            sourceAssets,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    }

    public async Task CopyToAsync(
        string destinationAssetsRoot,
        bool includeUnchangedSourceAssets,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Directory.CreateDirectory(destinationAssetsRoot);
        if (includeUnchangedSourceAssets)
        {
            foreach (var source in _sourceAssetsRoots.Reverse())
                if (Directory.Exists(source))
                    await CopyTreeAsync(source, destinationAssetsRoot, validatePng: false, cancellationToken)
                        .ConfigureAwait(false);
        }
        if (Directory.Exists(AssetsRoot))
        {
            await CopyTreeAsync(AssetsRoot, destinationAssetsRoot, validatePng: true, cancellationToken)
                .ConfigureAwait(false);
        }
        foreach (var removed in _removed)
        {
            var destination = ResolveContainedPath(destinationAssetsRoot, removed);
            if (File.Exists(destination)) File.Delete(destination);
        }
    }

    public static async Task CopyTreeAsync(
        string sourceRoot,
        string destinationRoot,
        bool validatePng,
        CancellationToken cancellationToken = default)
    {
        var sourceFull = Path.GetFullPath(sourceRoot);
        var destinationFull = Path.GetFullPath(destinationRoot);
        foreach (var directory in Directory.EnumerateDirectories(sourceFull, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            RejectReparsePoint(directory);
            Directory.CreateDirectory(ResolveContainedPath(destinationFull, Path.GetRelativePath(sourceFull, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(sourceFull, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            RejectReparsePoint(file);
            if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
            if (validatePng) ValidatePng(file);
            var destination = ResolveContainedPath(destinationFull, Path.GetRelativePath(sourceFull, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 131072,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static Dictionary<string, string> CaptureHashes(string root)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(root)) return result;
        foreach (var file in Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories))
        {
            RejectReparsePoint(file);
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            using var stream = File.OpenRead(file);
            result[relative] = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        return result;
    }

    private static void ValidatePng(string path)
    {
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Only PNG assets are supported: '{path}'.");
        try
        {
            using var stream = File.OpenRead(path);
            using var codec = SKCodec.Create(stream);
            if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png)
                throw new InvalidDataException($"Asset '{path}' does not contain PNG image data.");
            var decodedBytes = checked((long)codec.Info.Width * codec.Info.Height * 4L);
            if (codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
                decodedBytes > AssetSession.DecodedImageBudgetBytes)
                throw new InvalidDataException(
                    $"Asset '{path}' exceeds the 64-MiB decoded-image safety limit.");
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or OverflowException)
        {
            throw new InvalidDataException($"Asset '{path}' is not a readable PNG.", exception);
        }
    }

    private static string ResolveContainedPath(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException("Asset paths must be relative.");
        var rootPrefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var resolved = Path.GetFullPath(Path.Combine(rootPrefix, relative));
        if (!resolved.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Asset path '{relative}' escapes the database bundle.");
        return resolved;
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"Asset path '{path}' uses a link or reparse point.");
    }
}
