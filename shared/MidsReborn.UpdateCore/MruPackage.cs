using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MidsReborn.UpdateCore;

public sealed record MruFile(string Path, long Size, string Sha256);

public sealed class MruMetadata
{
    public int FormatVersion { get; set; } = 2;
    public string Component { get; set; } = "";
    public string Version { get; set; } = "";
    public int ProviderSchema { get; set; }
    public string MinimumAppVersion { get; set; } = "0.0";
    public List<MruFile> Files { get; set; } = [];
}

public static class MruPackage
{
    private static readonly byte[] Magic = "MRU2"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private const int MaximumFiles = 20000;
    private const long MaximumTotalBytes = 4L * 1024 * 1024 * 1024;

    public static async Task<MruMetadata> ReadMetadataAsync(string package, CancellationToken cancellationToken = default)
    {
        await using var input = File.OpenRead(package);
        var magic = new byte[4];
        await input.ReadExactlyAsync(magic, cancellationToken);
        if (!magic.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Unsupported MRU package format.");
        var lengthBytes = new byte[4];
        await input.ReadExactlyAsync(lengthBytes, cancellationToken);
        var length = BitConverter.ToInt32(lengthBytes);
        if (length is <= 0 or > 4_194_304) throw new InvalidDataException("Invalid MRU header size.");
        var bytes = new byte[length];
        await input.ReadExactlyAsync(bytes, cancellationToken);
        var metadata = JsonSerializer.Deserialize<MruMetadata>(bytes, Json)
            ?? throw new InvalidDataException("Missing MRU metadata.");
        ValidateMetadata(metadata);
        return metadata;
    }

    public static async Task<bool> MatchesDirectoryAsync(string directory, MruMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(directory)) return false;
        foreach (var file in metadata.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(directory, file.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return false;
            await using var input = File.OpenRead(path);
            if (input.Length != file.Size ||
                !Convert.ToHexString(await SHA256.HashDataAsync(input, cancellationToken))
                    .Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    public static async Task<MruMetadata> CreateAsync(string sourceDirectory, string destination,
        string component, string version, int providerSchema = 0, string minimumAppVersion = "0.0",
        Func<string, bool>? includeFile = null,
        CancellationToken cancellationToken = default)
    {
        var source = Path.GetFullPath(sourceDirectory);
        InstallLayout.ValidateSegment(component);
        InstallLayout.ValidateSegment(version);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
        var metadata = new MruMetadata
        {
            Component = component, Version = version, ProviderSchema = providerSchema,
            MinimumAppVersion = minimumAppVersion
        };
        foreach (var path in EnumerateRegularFiles(source)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, path).Replace('\\', '/');
            ValidateRelativePath(relative);
            if (includeFile is not null && !includeFile(relative)) continue;
            await using var input = File.OpenRead(path);
            var hash = await SHA256.HashDataAsync(input, cancellationToken);
            metadata.Files.Add(new MruFile(relative, input.Length, Convert.ToHexString(hash).ToLowerInvariant()));
        }
        ValidateMetadata(metadata);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var header = JsonSerializer.SerializeToUtf8Bytes(metadata, Json);
        await output.WriteAsync(Magic, cancellationToken);
        await output.WriteAsync(BitConverter.GetBytes(header.Length), cancellationToken);
        await output.WriteAsync(header, cancellationToken);
        using (var compressed = new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true))
        using (var tar = new TarWriter(compressed, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var file in metadata.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await using var input = File.OpenRead(Path.Combine(source, file.Path.Replace('/', Path.DirectorySeparatorChar)));
                var entry = new PaxTarEntry(TarEntryType.RegularFile, file.Path) { DataStream = input };
                tar.WriteEntry(entry);
            }
        }
        await output.FlushAsync(cancellationToken);
        return metadata;
    }

    public static async Task<MruMetadata> ExtractAsync(string package, string destination,
        CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(destination);
        Directory.CreateDirectory(root);
        await using var input = File.OpenRead(package);
        var magic = new byte[4];
        await input.ReadExactlyAsync(magic, cancellationToken);
        if (!magic.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Unsupported MRU package format.");
        var lengthBytes = new byte[4];
        await input.ReadExactlyAsync(lengthBytes, cancellationToken);
        var headerLength = BitConverter.ToInt32(lengthBytes);
        if (headerLength is <= 0 or > 4_194_304) throw new InvalidDataException("Invalid MRU header size.");
        var header = new byte[headerLength];
        await input.ReadExactlyAsync(header, cancellationToken);
        var metadata = JsonSerializer.Deserialize<MruMetadata>(header, Json)
            ?? throw new InvalidDataException("Missing MRU metadata.");
        ValidateMetadata(metadata);
        var expected = metadata.Files.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var compressed = new BrotliStream(input, CompressionMode.Decompress, leaveOpen: true);
        using var tar = new TarReader(compressed, leaveOpen: true);
        TarEntry? entry;
        while ((entry = tar.GetNextEntry()) is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.EntryType != TarEntryType.RegularFile || !expected.TryGetValue(entry.Name, out var file) ||
                !extracted.Add(entry.Name) || entry.Length != file.Size)
                throw new InvalidDataException($"Unexpected MRU entry: {entry.Name}");
            ValidateRelativePath(entry.Name);
            var path = Path.GetFullPath(Path.Combine(root, entry.Name.Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("MRU entry escapes staging.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await entry.DataStream!.CopyToAsync(output, cancellationToken);
            await using var verify = File.OpenRead(path);
            if (verify.Length != file.Size ||
                !Convert.ToHexString(await SHA256.HashDataAsync(verify, cancellationToken))
                    .Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"MRU file failed verification: {entry.Name}");
        }
        if (extracted.Count != expected.Count) throw new InvalidDataException("MRU package is incomplete.");
        return metadata;
    }

    private static void ValidateMetadata(MruMetadata metadata)
    {
        if (metadata.FormatVersion != 2) throw new InvalidDataException("Unsupported MRU version.");
        InstallLayout.ValidateSegment(metadata.Component);
        InstallLayout.ValidateSegment(metadata.Version);
        if (metadata.Files.Count is 0 or > MaximumFiles || metadata.Files.Sum(file => file.Size) > MaximumTotalBytes)
            throw new InvalidDataException("MRU file count or size is invalid.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in metadata.Files)
        {
            ValidateRelativePath(file.Path);
            if (!seen.Add(file.Path) || file.Size < 0 || file.Sha256.Length != 64 ||
                !file.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException($"Invalid MRU file record: {file.Path}");
        }
    }

    private static void ValidateRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.Contains('\\') ||
            path.Split('/').Any(part => part is "" or "." or ".." ||
                                       part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException($"Invalid MRU path: {path}");
    }

    private static IEnumerable<string> EnumerateRegularFiles(string source)
    {
        var pending = new Stack<string>();
        pending.Push(source);
        while (pending.TryPop(out var directory))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException($"Package source contains a link: {path}");
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(path);
                else yield return path;
            }
        }
    }
}
